using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace ClipboardPlusPlus
{
    internal sealed class ClipCollection : ObservableCollection<ClipEntry>
    {
        internal ClipCollection(IEnumerable<ClipEntry> items) : base(items) { }
        internal void Replace(IEnumerable<ClipEntry> items)
        {
            CheckReentrancy(); Items.Clear(); foreach (var item in items) Items.Add(item);
            OnPropertyChanged(new PropertyChangedEventArgs("Count")); OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
}
