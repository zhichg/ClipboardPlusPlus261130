using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private void InitializeSidebarMenu()
        {
            Get<Button>("SettingsButton").Click += delegate { if (!loadingHistory && !historyLoadFailed) ShowSettings(); };
        }

        private static TextBlock SidebarMenuIcon(string glyph)
        {
            return new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        }
    }
}
