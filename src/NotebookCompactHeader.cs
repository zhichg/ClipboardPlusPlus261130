using System.Windows;
using System.Windows.Controls;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        // The notebook search shares the title bar slot with the history search, so it always has room and no
        // longer collapses to an icon on narrow windows. The icon button simply focuses the box.
        private void InitializeNotebookCompactHeader()
        {
            Get<Button>("NotebookSearchToggle").Click += delegate { ExpandNotebookSearch(); };
            RefreshNotebookSearchWidth();
        }
        private void ExpandNotebookSearch()
        {
            RefreshNotebookSearchWidth(); Get<TextBox>("NotebookSearch").Focus();
        }
        private void RefreshNotebookSearchWidth()
        {
            Get<Border>("NotebookSearchSurface").Width = double.NaN;
            Get<Grid>("NotebookSearchInput").Visibility = Visibility.Visible;
        }
    }
}
