using System;
using System.Collections.Generic;
using System.Globalization;

namespace Elympics
{
    internal abstract class Parameter
    {
        /// <summary>
        /// Greater number means higher priority.
        /// </summary>
        public int Priority { get; private set; }
        public abstract Type Type { get; }
        public ValueSource ValueSource { get; private set; }

        public string EnvironmentVariableName { get; init; }
        public string QueryKey { get; init; }
        public string LongArgumentName { get; init; }
        public char? ShortArgumentName { get; init; }
        public int? ArgumentIndex { get; init; }
        /// <summary>Describes the values that pass validation, for the error message.</summary>
        public string ExpectedFormat { get; init; }
        /// <summary>The value is a secret, so logs show <see cref="RedactedValue"/> instead.</summary>
        public bool IsSensitive { get; init; }

        public const string RedactedValue = "<redacted>";

        protected bool IsPresent { get; private set; }
        protected string RawValue { get; private set; }

        private readonly Func<string, bool> _validate;

        protected Parameter(string envVarName = null, string queryKey = null, string longArgName = null,
            char? shortArgName = null, int? argIndex = null, Func<string, bool> validate = null)
        {
            EnvironmentVariableName = envVarName;
            QueryKey = queryKey;
            LongArgumentName = longArgName;
            ShortArgumentName = shortArgName;
            ArgumentIndex = argIndex;
            _validate = validate;
        }

        public string GetRawValue() => IsPresent ? RawValue : null;

        public void SetRawValue(string value, int valueIndex = 0, ValueSource source = ValueSource.Unknown)
        {
            Priority = valueIndex;
            RawValue = value;
            IsPresent = true;
            ValueSource = source;
        }

        protected void ValidateRawValue()
        {
            if (_validate == null || _validate(RawValue))
                return;
            var expected = ExpectedFormat != null ? $" (expected {ExpectedFormat})" : string.Empty;
            throw new ArgumentException($"Provided value: {RawValue} failed validation{expected}");
        }

        public void ValidateAndParseRawValue()
        {
            if (!IsPresent)
                return;
            ValidateRawValue();
            ParseRawValue();
        }

        public virtual void Reset()
        {
            RawValue = null;
            Priority = 0;
            IsPresent = false;
            ValueSource = ValueSource.Unknown;
        }

        protected abstract void ParseRawValue();
        public abstract string GetValueAsString();

        protected static string ToStringInvariant(object value) =>
            value switch
            {
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                IReadOnlyDictionary<string, string> pairs => ParameterList.FormatKeyValuePairs(pairs),
                _ => $"{value}",
            };
    }

    internal class ValueParameter<T> : Parameter
        where T : struct
    {
        public override Type Type => typeof(T);

        private T? _parsedValue;
        private readonly Func<string, T> _parse;

        public ValueParameter(string envVarName = null, string queryKey = null, string longArgName = null,
            char? shortArgName = null, int? argIndex = null, Func<string, bool> validate = null, Func<string, T> parse = null)
            : base(envVarName, queryKey, longArgName, shortArgName, argIndex, validate)
        {
            _parse = parse;
            _parse ??= rawValue => (T)Convert.ChangeType(rawValue, typeof(T), CultureInfo.InvariantCulture);
        }

        public T GetValue(T defaultValue) => _parsedValue ?? defaultValue;

        public T? GetValue() => _parsedValue;

        public override void Reset()
        {
            base.Reset();
            _parsedValue = default;
        }

        protected override void ParseRawValue()
        {
            if (!IsPresent)
                return;
            _parsedValue = _parse(RawValue);
        }

        public override string GetValueAsString() => _parsedValue is not null ? ToStringInvariant(_parsedValue) : null;
    }

    internal class Parameter<T> : Parameter
        where T : class
    {
        public override Type Type => typeof(T);

        private T _parsedValue;
        private bool _isParsed;
        private readonly Func<string, T> _parse;
        private readonly Func<T, ValueSource, string> _checkValue;

        /// <param name="checkValue">Runs on the parsed value and its source. Returns an error message to reject the value, or null.</param>
        public Parameter(string envVarName = null, string queryKey = null, string longArgName = null,
            char? shortArgName = null, int? argIndex = null, Func<string, bool> validate = null, Func<string, T> parse = null,
            Func<T, ValueSource, string> checkValue = null)
            : base(envVarName, queryKey, longArgName, shortArgName, argIndex, validate)
        {
            _checkValue = checkValue;
            _parse = parse;
            _parse ??= rawValue => (T)Convert.ChangeType(rawValue, typeof(T));
        }

        public T GetValue(T defaultValue = default) => _isParsed ? _parsedValue : defaultValue;

        public override void Reset()
        {
            base.Reset();
            _parsedValue = default;
            _isParsed = false;
        }

        protected override void ParseRawValue()
        {
            if (!IsPresent)
                return;
            var parsedValue = _parse(RawValue);
            var error = _checkValue?.Invoke(parsedValue, ValueSource);
            if (error != null)
                throw new ArgumentException(error);
            _parsedValue = parsedValue;
            _isParsed = true;
        }

        public override string GetValueAsString() => _isParsed ? ToStringInvariant(_parsedValue) : null;
    }
}
