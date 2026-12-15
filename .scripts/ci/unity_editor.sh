#!/usr/bin/env bash
# Runs the Unity Editor with the given arguments; pass -logFile /dev/stdout. Exits with a code CI retries when:
# - Unity crashed (a fatal signal, a mono or native crash report): 134, as for an abort. After a crash, or after it starts
#   to quit, Unity can hang until the job times out, so it's killed UNITY_CRASH_GRACE_SECONDS after a crash or
#   UNITY_QUIT_GRACE_SECONDS after the quit message, also with 134.
# - the kernel killed a build tool such as il2cpp (exit 137, usually out of memory): 75. Unity itself exits with 1 then.

CRASH_GRACE=${UNITY_CRASH_GRACE_SECONDS:-30}
QUIT_GRACE=${UNITY_QUIT_GRACE_SECONDS:-300}
FLAG_DIR=$(mktemp -d)
CRASH_FLAG=$FLAG_DIR/crashed
QUIT_FLAG=$FLAG_DIR/quitting
HUNG_FLAG=$FLAG_DIR/hung
TOOL_KILLED_FLAG=$FLAG_DIR/tool-killed
LOG_PIPE=$FLAG_DIR/log
mkfifo "$LOG_PIPE"

while IFS= read -r line; do
  printf '%s\n' "$line"
  line=${line%$'\r'}
  case $line in
    *"Caught fatal signal"* | *"fatal error in the mono runtime"* | *"Native Crash Reporting"* | \
      *"Segmentation fault"* | *"Aborted (core dumped)"*)
      touch "$CRASH_FLAG" 2>/dev/null ;;
    *"Batchmode quit successfully invoked"* | *"Test run completed. Exiting with code"*)
      touch "$QUIT_FLAG" 2>/dev/null ;;
  esac
  # The build pipeline prints a failed tool's exit code on the line after "##### ExitCode".
  [[ $previous == "##### ExitCode" && $line == "137" ]] && touch "$TOOL_KILLED_FLAG" 2>/dev/null
  previous=$line
done < "$LOG_PIPE" &
READER_PID=$!

# Its own session (and process group), so killing it also kills Xvfb and Unity's child processes.
setsid ${UNITY_EXECUTABLE:-xvfb-run --auto-servernum --server-args='-screen 0 640x480x24' unity-editor} "$@" \
  > "$LOG_PIPE" 2>&1 &
UNITY_PID=$!

(
  crash_wait=0
  quit_wait=0
  while :; do
    sleep 1
    [ -e "$CRASH_FLAG" ] && crash_wait=$((crash_wait + 1))
    [ -e "$QUIT_FLAG" ] && quit_wait=$((quit_wait + 1))
    if [ "$crash_wait" -gt "$CRASH_GRACE" ]; then
      echo "Unity didn't exit ${CRASH_GRACE} s after a crash; killing it" >&2
      break
    fi
    if [ "$quit_wait" -gt "$QUIT_GRACE" ]; then
      echo "Unity didn't exit ${QUIT_GRACE} s after it started to quit; killing it" >&2
      break
    fi
  done
  touch "$HUNG_FLAG"
  kill -KILL -- "-$UNITY_PID" 2>/dev/null || kill -KILL "$UNITY_PID"
) &
WATCHDOG_PID=$!

# 2>/dev/null drops bash's "Killed" notice, which repeats the whole command.
wait "$UNITY_PID" 2>/dev/null
UNITY_EXIT_CODE=$?
kill "$WATCHDOG_PID" 2>/dev/null

# Leftover Unity processes can keep the log pipe open, so the reader gets at most 10 s to finish.
for _ in {1..100}; do
  kill -0 "$READER_PID" 2>/dev/null || break
  sleep 0.1
done
kill "$READER_PID" 2>/dev/null

if [ "$UNITY_EXIT_CODE" -ne 0 ]; then
  if [ -e "$TOOL_KILLED_FLAG" ]; then
    echo "A build tool was killed (exit 137), most likely for lack of memory; exiting with 75 for a retry" >&2
    UNITY_EXIT_CODE=75
  elif [ -e "$CRASH_FLAG" ] || [ -e "$HUNG_FLAG" ]; then
    UNITY_EXIT_CODE=134
  fi
fi
rm -rf "$FLAG_DIR"
exit "$UNITY_EXIT_CODE"
