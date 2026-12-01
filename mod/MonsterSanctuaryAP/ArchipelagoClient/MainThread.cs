using System;
using System.Collections.Generic;

namespace MonsterSanctuaryAP.ArchipelagoClient
{
    // Archipelago callbacks arrive on the websocket thread. Unity objects (UI,
    // inventory, popups) may only be touched on the main thread, so callbacks are
    // posted here and run from the plugin's Update().
    public static class MainThread
    {
        private static readonly Queue<Action> _pending = new();
        private static readonly object _lock = new();

        public static void Post(Action action)
        {
            if (action == null) return;
            lock (_lock) _pending.Enqueue(action);
        }

        public static void RunPending()
        {
            while (true)
            {
                Action next;
                lock (_lock)
                {
                    if (_pending.Count == 0) return;
                    next = _pending.Dequeue();
                }
                try { next(); }
                catch (Exception ex) { MonsterSanctuaryAPPlugin.Log.LogError($"[AP] Main-thread callback failed: {ex}"); }
            }
        }
    }
}
