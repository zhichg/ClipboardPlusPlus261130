using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private bool restoringWorkspace, workspaceNavigationPending;

        private void RememberNotebookViewMode()
        {
            var note = ActiveNotebook;
            if (loadingNotebook || loadingHistory || historyLoadFailed || note == null || note.PreviewMode == notebookReading) return;
            note.PreviewMode = notebookReading;
            QueueSave();
        }

        private void RememberWorkspaceState()
        {
            if (loadingHistory || historyLoadFailed || restoringWorkspace) return;
            string page = CollectionTag();
            if (state.LastView == page && state.LastHistoryType == typeFilter) return;
            state.LastView = page; state.LastHistoryType = typeFilter;
            QueueSave();
        }

        private void RestoreWorkspaceState()
        {
            if (loadingHistory || historyLoadFailed) return;
            string page = state.LastView ?? "All", kind = state.LastHistoryType;
            restoringWorkspace = true;
            try
            {
                Button collection;
                if (page == "Notebook") collection = Get<Button>("NavNotebook");
                else if (page == "Favorites") collection = Get<Button>("NavFavorites");
                else if (page == "Notes") collection = Get<Button>("NavNotes");
                else if (page.StartsWith("Group:", StringComparison.Ordinal)) collection = groupNavigation.FirstOrDefault(button => (string)button.Tag == page) ?? Get<Button>("NavAll");
                else collection = Get<Button>("NavAll");
                // Invoke navigation directly: the notebook button's Click also opens the folder menu.
                Navigate(collection, new RoutedEventArgs());
                if (!notebookActive)
                {
                    var tab = typeTabs.FirstOrDefault(button => (string)button.Tag == kind);
                    if (tab != null && kind != "All") Navigate(tab, new RoutedEventArgs());
                }
            }
            finally { restoringWorkspace = false; }
            RememberWorkspaceState();
        }

        private void FocusCurrentWorkspace()
        {
            if (!notebookActive) { list.Focus(); return; }
            if (!notebookReading) { RichEditor.Focus(); return; }
            var reading = Get<ScrollViewer>("NotebookReading"); reading.Focusable = true; reading.Focus();
        }
    }
}
