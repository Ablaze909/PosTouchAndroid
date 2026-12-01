using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace PosTouch.App.Controlli
{
    /// <summary>
    /// Lista per le CollectionView che cambia TUTTO il contenuto con un solo avviso (Reset) invece di uno per elemento:
    /// la vista resta la stessa e riusa le sue celle.
    /// </summary>
    public class ListaRicaricabile<T> : ObservableCollection<T>
    {
        public void Ricarica(IEnumerable<T> nuovi)
        {
            CheckReentrancy();
            Items.Clear();
            foreach (var x in nuovi) Items.Add(x);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
}
