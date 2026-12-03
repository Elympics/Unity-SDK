using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Elympics.Cysharp.Threading.Tasks;

namespace Elympics.Tests.BuildOnlyFixtures
{
    /// <summary>Unmarked code that marked bodies call: it ships in every build.</summary>
    public static class FixtureLog
    {
        public static int Calls;

        public static void Use(string text) => Calls += text.Length;
    }

    public struct ShapeStruct
    {
        public int Number;
        public string Text;
    }

    public class ServerShapes
    {
        [ElympicsServerBuildOnly]
        public void ReturnVoid() => FixtureLog.Use("ELYMPICS_CANARY_SERVER:void");

        [ElympicsServerBuildOnly]
        public int ReturnInt()
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:int");
            return 7;
        }

        [ElympicsServerBuildOnly]
        public long ReturnLong()
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:long");
            return 7L;
        }

        [ElympicsServerBuildOnly]
        public float ReturnFloat()
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:float");
            return 7f;
        }

        [ElympicsServerBuildOnly]
        public double ReturnDouble()
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:double");
            return 7d;
        }

        [ElympicsServerBuildOnly]
        public bool ReturnBool()
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:bool");
            return true;
        }

        [ElympicsServerBuildOnly]
        public string ReturnString() => "ELYMPICS_CANARY_SERVER:string";

        [ElympicsServerBuildOnly]
        public ShapeStruct ReturnStruct() => new() { Number = 7, Text = "ELYMPICS_CANARY_SERVER:struct" };

        [ElympicsServerBuildOnly]
        public T ReturnGeneric<T>(T value)
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:generic");
            return value;
        }

        [ElympicsServerBuildOnly]
        public bool TryGet(out int number, out string text)
        {
            number = 7;
            text = "ELYMPICS_CANARY_SERVER:out";
            return true;
        }

        [ElympicsServerBuildOnly]
        public Task ReturnTask()
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:task");
            return Task.Delay(1);
        }

        [ElympicsServerBuildOnly]
        public async Task<int> ReturnTaskOfIntAsync()
        {
            await Task.Yield();
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:task-of-int");
            return 7;
        }

        [ElympicsServerBuildOnly]
        public async UniTask ReturnUniTaskAsync()
        {
            await UniTask.Yield();
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:unitask");
        }

        [ElympicsServerBuildOnly]
        public UniTask<int> ReturnUniTaskOfInt()
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:unitask-of-int");
            return UniTask.FromResult(7);
        }

        [ElympicsServerBuildOnly]
        public IEnumerator ReturnIterator()
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:iterator");
            yield return "ELYMPICS_CANARY_SERVER:iterator-item";
        }

        [ElympicsServerBuildOnly]
        public IEnumerable<int> ReturnSequence()
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:sequence");
            yield return 7;
        }

        [ElympicsServerBuildOnly]
        public async IAsyncEnumerable<int> ReturnAsyncSequence()
        {
            await Task.Yield();
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:async-sequence");
            yield return 7;
        }

        [ElympicsServerBuildOnly]
        public int UseLambdas(int seed)
        {
            Func<int, int> closure = x => x + seed + "ELYMPICS_CANARY_SERVER:closure".Length;
            Action lambda = () => FixtureLog.Use("ELYMPICS_CANARY_SERVER:lambda");
            lambda();
            return closure(CountLocally());

            static int CountLocally() => "ELYMPICS_CANARY_SERVER:local-function".Length;
        }

        [ElympicsServerBuildOnly]
        public byte[] ReturnBlob() => new byte[] { 69, 76, 89, 77, 80, 73, 67, 83, 95, 66, 76, 79, 66, 95, 83, 51 };

        [ElympicsServerBuildOnly]
        public byte[] ReturnSharedBlob() => new byte[] { 69, 76, 89, 77, 80, 73, 67, 83, 95, 66, 76, 79, 66, 95, 83, 72 };

        public byte[] ReturnSharedBlobUnmarked() => new byte[] { 69, 76, 89, 77, 80, 73, 67, 83, 95, 66, 76, 79, 66, 95, 83, 72 };

        [ElympicsServerBuildOnly]
        public int Property
        {
            get
            {
                FixtureLog.Use("ELYMPICS_CANARY_SERVER:property");
                return 7;
            }
        }

        [ElympicsServerBuildOnly]
        public int AutoProperty { get; set; }

        [ElympicsServerBuildOnly]
        public event Action Event;

        public void RaiseEvent() => Event?.Invoke();

        [ElympicsServerBuildOnly]
        [DllImport("elympics_fixture_native")]
        public static extern int GetNativeSecret();
    }

    public class ClientShapes
    {
        [ElympicsClientBuildOnly]
        public int ReturnInt()
        {
            FixtureLog.Use("ELYMPICS_CANARY_CLIENT:int");
            return 7;
        }

        public int Keep() => "ELYMPICS_KEEP:client-shapes".Length;
    }

    [ElympicsClientBuildOnly]
    public class ClientOnlyService
    {
        public void Render() => FixtureLog.Use("ELYMPICS_CANARY_CLIENT:render");
    }
}
