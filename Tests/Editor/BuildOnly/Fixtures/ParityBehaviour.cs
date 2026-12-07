using System;
using UnityEngine;

namespace Elympics.Tests.BuildOnlyFixtures
{
    /// <summary>An unmarked component with marked members: its <see cref="ElympicsVar"/> layout must not change when they are stripped.</summary>
    public class ParityBehaviour : ElympicsMonoBehaviour
    {
        public ElympicsInt Score = new(5);
        [SerializeField] private ElympicsBool flag = new(true, false);
        private readonly ElympicsArray<ElympicsInt> _slots = new(3, () => new ElympicsInt(1));

        [ElympicsServerBuildOnly]
        public void ApplyServerRules()
        {
            Func<int, int> add = x => x + Score.Value + _slots.Values.Count;
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:parity-method" + add(1) + flag.Value);
        }

        [ElympicsServerBuildOnly]
        public int ServerScore => Score.Value + "ELYMPICS_CANARY_SERVER:parity-property".Length;

        [ElympicsServerBuildOnly]
        public event Action ServerEvent;

        public void RaiseServerEvent() => ServerEvent?.Invoke();

        [ElympicsClientBuildOnly]
        public void ShowClientEffects() => FixtureLog.Use("ELYMPICS_CANARY_CLIENT:parity");
    }
}
