using System;
using System.Collections.Generic;
using System.Linq;

namespace ClipboardPlusPlus
{
    internal static class NotebookState
    {
        internal const string Archive = ":archive", Unfiled = ":unfiled";

        internal static bool InScope(NotebookEntry note, string scope)
        {
            if (scope == Archive) return note.Archived;
            return !note.Archived && (scope == null || note.FolderId == (scope == Unfiled ? null : scope));
        }

        internal static NotebookEntry Create(string text = "")
        {
            var now = DateTime.Now;
            return new NotebookEntry { Id = Guid.NewGuid().ToString("N"), Text = text ?? "", CreatedAt = now, UpdatedAt = now };
        }

        internal static void Normalize(AppState state)
        {
            state.Notebooks = (state.Notebooks ?? new List<NotebookEntry>()).Where(n => n != null).ToList();
            state.DeletedNotebooks = (state.DeletedNotebooks ?? new List<NotebookEntry>()).Where(n => n != null && n.DeletedAt.HasValue && n.DeletedAt.Value > DateTime.Now.AddDays(-30)).ToList();
            var folderIds = new HashSet<string>();
            state.NotebookFolders = (state.NotebookFolders ?? new List<NotebookFolder>()).Where(f => f != null &&
                !string.IsNullOrWhiteSpace(f.Name) && !string.IsNullOrWhiteSpace(f.Id) && f.Id != Archive && f.Id != Unfiled && folderIds.Add(f.Id)).ToList();
            foreach (var note in state.Notebooks.Concat(state.DeletedNotebooks))
                if (note.FolderId != null && !folderIds.Contains(note.FolderId)) note.FolderId = null;
            if (state.NotebookScope != Archive && state.NotebookScope != Unfiled && !folderIds.Contains(state.NotebookScope)) state.NotebookScope = null;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var note in state.Notebooks)
            {
                if (string.IsNullOrWhiteSpace(note.Id) || !ids.Add(note.Id)) { note.Id = Guid.NewGuid().ToString("N"); ids.Add(note.Id); }
                note.Text = note.Text ?? "";
                note.Versions = (note.Versions ?? new List<NotebookVersion>()).Where(v => v != null).Take(30).ToList();
                if (note.CreatedAt == DateTime.MinValue) note.CreatedAt = note.UpdatedAt == DateTime.MinValue ? DateTime.Now : note.UpdatedAt;
                if (note.UpdatedAt == DateTime.MinValue) note.UpdatedAt = note.CreatedAt;
            }
            if (state.Notebooks.Count == 0) state.Notebooks.Add(Create(state.NotebookText));
            // Older versions displayed creation order, regardless of the JSON array order.
            state.Notebooks = state.Notebooks.Any(n => n.Order.HasValue)
                ? state.Notebooks.OrderByDescending(n => n.Pinned).ThenBy(n => n.Order ?? int.MaxValue).ThenBy(n => n.CreatedAt).ToList()
                : state.Notebooks.OrderByDescending(n => n.Pinned).ThenBy(n => n.CreatedAt).ToList();
            Reindex(state.Notebooks);
            var visible = state.Notebooks.Where(n => InScope(n, state.NotebookScope));
            var active = visible.FirstOrDefault(n => n.Id == state.ActiveNotebookId) ?? visible.OrderByDescending(n => n.UpdatedAt).ThenByDescending(n => n.CreatedAt).FirstOrDefault();
            state.ActiveNotebookId = active == null ? null : active.Id;
            // Keep the legacy field as a mirror of the active document for existing data readers.
            state.NotebookText = active == null ? "" : active.Text;
        }

        internal static void Reindex(IList<NotebookEntry> notes)
        {
            for (int i = 0; i < notes.Count; i++) notes[i].Order = i;
        }

        // insertionIndex refers to a gap in the original list, including either end.
        internal static bool Move(List<NotebookEntry> notes, NotebookEntry note, int insertionIndex)
        {
            int before = notes.IndexOf(note);
            if (before < 0 || insertionIndex < 0 || insertionIndex > notes.Count) return false;
            int after = insertionIndex > before ? insertionIndex - 1 : insertionIndex;
            int pinned = notes.Count(n => n.Pinned);
            after = note.Pinned ? Math.Min(after, pinned - 1) : Math.Max(after, pinned);
            if (before == after) return false;
            notes.RemoveAt(before); notes.Insert(after, note); Reindex(notes); return true;
        }
    }
}
