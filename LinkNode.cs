using System.Collections.ObjectModel;       // Подключение ObservableCollection для хранения дочерних узлов
using System.ComponentModel;                // Подключение INotifyPropertyChanged для уведомления об изменении свойств
using System.Runtime.CompilerServices;      // Подключение атрибута CallerMemberName
using System.Windows.Media;                 // Подключение типов графики (Brush, Brushes)

namespace LinkTree                          // Объявление пространства имён проекта LinkTree
{
    // Класс узла дерева ссылок, реализующий уведомление об изменении свойств
    public class LinkNode : INotifyPropertyChanged
    {
        // Приватное поле для хранения текстовой метки статуса
        private string _statusText = "В очереди...";

        // Приватное поле для хранения цвета статуса (по умолчанию серый)
        private Brush _statusColor = Brushes.Gray;

        // Свойство URL узла
        public string Url { get; set; }

        // Свойство глубины узла в дереве
        public int Depth { get; set; }

        // Коллекция дочерних узлов
        public ObservableCollection<LinkNode> Children { get; set; } = new ObservableCollection<LinkNode>();

        // Свойство текстовой метки статуса с уведомлением об изменении
        public string StatusText
        {
            get => _statusText;                               // Возврат текущего значения статуса
            set { _statusText = value; OnPropertyChanged(); } // Установка значения и уведомление об изменении
        }

        // Свойство цвета статуса с уведомлением об изменении
        public Brush StatusColor
        {
            get => _statusColor;                              // Возврат текущего значения цвета
            set { _statusColor = value; OnPropertyChanged(); } // Установка значения и уведомление об изменении
        }

        // Конструктор узла с заданными URL и глубиной
        public LinkNode(string url, int depth)
        {
            Url = url;                                        // Присвоение URL узла
            Depth = depth;                                    // Присвоение глубины узла
        }

        // Событие уведомления об изменении свойства
        public event PropertyChangedEventHandler PropertyChanged;

        // Метод вызова события PropertyChanged с автоматическим именем вызывающего члена
        protected void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}