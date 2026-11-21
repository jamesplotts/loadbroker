using Railroader.Modding;
using UnityEngine;

namespace LoadBroker
{
    // Entry point for Railroader's built-in mod loader (0.6+). This class must not
    // touch Harmony types: they only resolve after HarmonyResolver is installed.
    public sealed class ModEntry : IModEntryPoint
    {
        internal static IModLogger Log;
        private static GameObject _runner;

        public void OnModLoad(IModContext context)
        {
            Log = context.Log;
            HarmonyResolver.Install(context.ModDirectory);
            Patcher.Patch(context.ModIdentifier);
            _runner = new GameObject("LoadBroker");
            Object.DontDestroyOnLoad(_runner);
            _runner.AddComponent<Runner>();
        }

        public void OnModUnload()
        {
            if (_runner != null)
                Object.Destroy(_runner);
            _runner = null;
            Patcher.Unpatch();
            Log = null;
        }
    }
}
