using System;
using System.Linq;

namespace ClipboardPlusPlus
{
    internal static class StartupFixture
    {
        internal static int Run(string root)
        {
            var store = new Store(root); var state = store.Load(); var seeds = state.Entries.ToArray();
            if (seeds.Length == 0) throw new InvalidOperationException("启动测量需要已有隔离示例数据");
            state.Entries.Clear();
            for (int index = 0; index < 5000; index++)
            {
                var entry = seeds[index % seeds.Length].Clone(); entry.Id = "startup-fixture-" + index;
                entry.CopiedAt = DateTime.Today.AddSeconds(index); state.Entries.Add(entry);
            }
            state.MaxItems = 5000; state.MaxMegabytes = 2048; store.Save(state);
            new HotkeySettings { MaxItems = 5000, MaxMegabytes = 2048, Paused = true, Modifiers = 3, Key = 0x86 }.Save(root);
            return 0;
        }
    }
}
