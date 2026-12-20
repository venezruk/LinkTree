using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace LinkTree
{
    public class LinkNode : INotifyPropertyChanged
    {
        private string _statusText = "В очереди...";
        private Brush _statusColor = Brushes.Gray;

        public string Url { get; set; }
        public int Depth { get; set; }
        public ObservableCollection<LinkNode> Children { get; set; } = new ObservableCollection<LinkNode>();

        public string StatusText
        {
            get => _statusText;
            set { _statusText = value; OnPropertyChanged(); }
        }

        public Brush StatusColor
        {
            get => _statusColor;
            set { _statusColor = value; OnPropertyChanged(); }
        }

        public LinkNode(string url, int depth)
        {
            Url = url;
            Depth = depth;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
