using System;
using UnityEngine;

namespace LoadBroker
{
    // Host only: leases broker cars as they come in and sends leased cars home once empty.
    internal sealed class Runner : MonoBehaviour
    {
        private const float Interval = 2f;
        private float _next;

        private void Update()
        {
            if (Time.unscaledTime < _next)
                return;
            _next = Time.unscaledTime + Interval;
            if (!Broker.IsHost)
                return;
            try
            {
                Broker.LeaseArrivals();
                Broker.ReturnEmpties();
            }
            catch (Exception ex)
            {
                ModEntry.Log?.Error("LoadBroker: " + ex.Message);
                _next = Time.unscaledTime + 30f; // don't flood the log
            }
        }
    }
}
