namespace Elympics
{
    /// <summary>One field of a behaviour's state that two snapshots disagree on. The values are empty in ELYMPICS_PRODUCTION builds.</summary>
    internal readonly struct StateDifference
    {
        public string Component { get; }
        public string Field { get; }
        public string Value1 { get; }
        public string Value2 { get; }

        public StateDifference(string component, string field, string value1, string value2)
        {
            Component = component;
            Field = field;
            Value1 = value1;
            Value2 = value2;
        }
    }
}
