using HtmlAgilityPack;                      // Подключение библиотеки HtmlAgilityPack для парсинга HTML-документов
using System.Collections.ObjectModel;       // Подключение ObservableCollection для привязки данных к TreeView
using System.Net;                           // Подключение типов сетевых протоколов (HttpStatusCode и др.)
using System.Net.Http;                      // Подключение HttpClient для выполнения HTTP-запросов
using System.Windows;                       // Подключение базовых типов WPF (Window, MessageBox, Application)
using System.Windows.Controls;              // Подключение элементов управления WPF (TreeView, TreeViewItem и др.)
using System.Windows.Input;                 // Подключение типов ввода (KeyEventArgs, MouseButtonEventArgs, Keyboard)
using System.Windows.Media;                 // Подключение типов графики (Brush, Brushes, VisualTreeHelper)

namespace LinkTree                          // Объявление пространства имён проекта LinkTree
{
    public partial class MainWindow : Window // Объявление частичного класса главного окна, наследующего Window
    {
        // Статический экземпляр HttpClient, используемый для всех HTTP-запросов приложения
        private static readonly HttpClient _httpClient = new HttpClient(new HttpClientHandler
        {
            // Игнорирование ошибки проверки SSL-сертификатов (включая сертификаты Минцифры и самоподписанные)
            ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true
        });

        // Множество уже добавленных в дерево URL с регистронезависимым сравнением для предотвращения зацикливания
        private HashSet<string> _discoveredUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Семафор, ограничивающий количество одновременно выполняемых HTTP-запросов (не более 8)
        private static readonly SemaphoreSlim _semaphore = new SemaphoreSlim(8);

        // Конструктор главного окна
        public MainWindow()
        {
            InitializeComponent();
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

            // Разрешаем TLS 1.2 и TLS 1.3
            System.Net.ServicePointManager.SecurityProtocol =
                System.Net.SecurityProtocolType.Tls12 | System.Net.SecurityProtocolType.Tls13;

            // Добавляем полные заголовки, как у обычного браузера
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("Accept",
                "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "ru-RU,ru;q=0.9,en-US;q=0.8,en;q=0.7");
        }

        // Обработчик нажатия правой кнопки мыши на элементе дерева
        // Обеспечение выделения элемента под курсором перед открытием контекстного меню
        private void LinksTreeView_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Получение исходного элемента, на который был произведён клик
            DependencyObject source = e.OriginalSource as DependencyObject;

            // Подъём по визуальному дереву до ближайшего TreeViewItem
            while (source != null && !(source is TreeViewItem))
            {
                source = VisualTreeHelper.GetParent(source);
            }

            // Выделение найденного TreeViewItem и подавление дальнейшей обработки события
            if (source is TreeViewItem item)
            {
                item.Focus();                   // Установка фокуса на элемент
                item.IsSelected = true;         // Установка признака выбранности элемента
                e.Handled = true;               // Подавление дальнейшей обработки события
            }
        }

        // Обработчик пункта контекстного меню «Копировать URL»
        // Копирование только URL выбранного узла в буфер обмена
        private void CopyUrlMenuItem_Click(object sender, RoutedEventArgs e)
        {
            // Проверка, что выбранный элемент является LinkNode
            if (LinksTreeView.SelectedItem is LinkNode selectedNode)
            {
                // Копирование URL выбранного узла в буфер обмена
                Clipboard.SetText(selectedNode.Url);
            }
        }

        // Обработчик пункта контекстного меню «Копировать статус и URL»
        // Копирование всей строки (статус и URL) выбранного узла в буфер обмена
        private void CopyFullLineMenuItem_Click(object sender, RoutedEventArgs e)
        {
            // Проверка, что выбранный элемент является LinkNode
            if (LinksTreeView.SelectedItem is LinkNode selectedNode)
            {
                // Формирование строки вида «Статус - URL» и копирование в буфер обмена
                Clipboard.SetText($"{selectedNode.StatusText} - {selectedNode.Url}");
            }
        }

        // Обработчик нажатия клавиш в TreeView
        // Копирование URL выбранного узла по сочетанию Ctrl + C
        private void LinksTreeView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Проверка сочетания клавиш Ctrl + C
            if (e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                // Проверка, что выбранный элемент является LinkNode
                if (LinksTreeView.SelectedItem is LinkNode selectedNode)
                {
                    // Копирование URL выбранного узла в буфер обмена
                    Clipboard.SetText(selectedNode.Url);
                    e.Handled = true;           // Подавление дальнейшей обработки события
                }
            }
        }

        // Метод оценки доступности ресурса по HTTP-коду ответа
        // Возврат текстовой метки статуса и цвета для отображения
        private (string StatusLabel, Brush Color) EvaluateAvailability(HttpStatusCode code)
        {
            // Получение числового значения HTTP-кода
            int numericCode = (int)code;

            // 2xx — Ресурс полностью доступен
            if (numericCode >= 200 && numericCode <= 299)
            {
                // Возврат метки «Доступен» с зелёным цветом
                return ($"Доступен ({numericCode} {code})", Brushes.Green);
            }

            // 3xx — Перенаправление (редирект)
            if (numericCode >= 300 && numericCode <= 399)
            {
                // Возврат метки «Редирект» с синим цветом
                return ($"Редирект ({numericCode} {code})", Brushes.DodgerBlue);
            }

            // 4xx — Ошибка клиента (404 Не найдено, 403 Доступ запрещен и т.д.)
            if (numericCode >= 400 && numericCode <= 499)
            {
                // Определение причины ошибки клиента по конкретному коду
                string reason = code switch
                {
                    HttpStatusCode.NotFound => "Не найден",                  // 404 — ресурс не найден
                    HttpStatusCode.Forbidden => "Доступ запрещен",          // 403 — доступ запрещён
                    HttpStatusCode.Unauthorized => "Требуется авторизация", // 401 — требуется авторизация
                    HttpStatusCode.TooManyRequests => "Слишком много запросов", // 429 — превышен лимит запросов
                    _ => "Недоступен (ошибка клиента)"                       // Прочие ошибки клиента
                };
                // Возврат метки с красным цветом
                return ($"{reason} ({numericCode})", Brushes.Red);
            }

            // 5xx — Ошибка на стороне сервера (500, 502, 503, 504)
            if (numericCode >= 500 && numericCode <= 599)
            {
                // Возврат метки «Ошибка сервера» с тёмно-красным цветом
                return ($"Ошибка сервера ({numericCode} {code})", Brushes.DarkRed);
            }

            // Возврат метки «Неизвестный статус» с серым цветом для прочих кодов
            return ($"Неизвестный статус ({numericCode})", Brushes.Gray);
        }

        // Обработчик нажатия кнопки «Старт»
        // Выполнение валидации входных данных и запуск процесса сканирования
        private async void BtnStart_Click(object sender, RoutedEventArgs e)
        {
            // Проверка корректности введённого URL
            if (!Uri.TryCreate(TxtUrl.Text.Trim(), UriKind.Absolute, out Uri rootUri))
            {
                // Вывод сообщения об ошибке при некорректном URL
                MessageBox.Show("Укажите корректный URL (с http:// или https://)", "Ошибка ввода ссылки", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // Проверка корректности введённой глубины сканирования
            if (!int.TryParse(TxtDepth.Text, out int maxDepth) || maxDepth < 0)
            {
                // Вывод сообщения об ошибке при некорректной глубине
                MessageBox.Show("Глубина должна быть целым числом >= 0", "Ошибка ввода значения глубины", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // Проверка корректности введённого таймаута
            if (!int.TryParse(TxtTimeout.Text, out int timeoutSec) || timeoutSec <= 0)
            {
                // Вывод сообщения об ошибке при некорректном таймауте
                MessageBox.Show("Таймаут должен быть больше 0 секунд", "Ошибка ввода значения таймаута", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // Блокировка кнопки «Старт» на время выполнения сканирования
            BtnStart.IsEnabled = false;

            // Очистка множества обнаруженных URL перед новым сканированием
            _discoveredUrls.Clear();

            // Нормализация корневого URL
            string normalizedRoot = NormalizeUrl(rootUri);

            // Добавление корневого URL в множество обнаруженных
            _discoveredUrls.Add(normalizedRoot);

            // Создание корневого узла дерева с глубиной 0
            var rootNode = new LinkNode(normalizedRoot, 0);

            // Привязка коллекции с корневым узлом к TreeView
            LinksTreeView.ItemsSource = new ObservableCollection<LinkNode> { rootNode };

            // Формирование таймаута из введённого количества секунд
            TimeSpan timeout = TimeSpan.FromSeconds(timeoutSec);

            // Построение дерева ссылок и одновременная проверка доступности
            await BuildAndCheckTreeAsync(rootNode, rootUri, maxDepth, timeout);

            // Разблокировка кнопки «Старт» после завершения сканирования
            BtnStart.IsEnabled = true;

            // Вывод сообщения об успешном завершении сканирования
            MessageBox.Show("Сканирование и проверка завершены!", "Успешное сканирование", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // Рекурсивный метод построения дерева ссылок и проверки доступности узлов
        private async Task BuildAndCheckTreeAsync(LinkNode currentNode, Uri rootUri, int maxDepth, TimeSpan timeout)
        {
            // Ожидание освобождения слота семафора для ограничения параллелизма (не более 8 одновременных запросов)
            await _semaphore.WaitAsync();
            try
            {
                // Установка промежуточного статуса «Проверка...» для текущего узла
                currentNode.StatusText = "Проверка...";

                // Создание источника отмены с заданным таймаутом
                using (var cts = new CancellationTokenSource(timeout))
                {
                    try
                    {
                        // Выполнение HTTP-запроса к URL текущего узла с учётом токена отмены
                        using (HttpResponseMessage response = await _httpClient.GetAsync(currentNode.Url, cts.Token))
                        {
                            // Оценка доступности ресурса по коду ответа
                            var availability = EvaluateAvailability(response.StatusCode);

                            // Установка текстовой метки статуса для текущего узла
                            currentNode.StatusText = availability.StatusLabel;

                            // Установка цвета статуса для текущего узла
                            currentNode.StatusColor = availability.Color;

                            // Проверка условий для парсинга вложенных ссылок: успешный ответ, глубина меньше максимальной, тип содержимого — HTML
                            if (response.IsSuccessStatusCode &&
                                currentNode.Depth < maxDepth &&
                                response.Content.Headers.ContentType?.MediaType == "text/html")
                            {
                                // Чтение HTML-содержимого ответа в строку
                                string html = await response.Content.ReadAsStringAsync();

                                // Выполнение извлечения ссылок в потоке UI-диспетчера для безопасной работы с деревом
                                Application.Current.Dispatcher.Invoke(() =>
                                {
                                    // Извлечение внутренних ссылок из HTML и добавление их в дерево
                                    ExtractInternalLinks(currentNode, html, rootUri);
                                });
                            }
                        }
                    }
                    catch (TaskCanceledException)
                    {
                        // Обработка таймаута: установка статуса «Недоступен (Таймаут)»
                        currentNode.StatusText = "Недоступен (Таймаут)";

                        // Установка тёмно-оранжевого цвета для статуса таймаута
                        currentNode.StatusColor = Brushes.DarkOrange;
                    }
                    catch (Exception ex)
                    {
                        // Обработка прочих исключений: установка статуса с текстом ошибки
                        currentNode.StatusText = $"Недоступен ({ex.Message})";

                        // Установка красного цвета для статуса ошибки
                        currentNode.StatusColor = Brushes.Red;
                    }
                }
            }
            finally
            {
                // Освобождение слота семафора для следующей ссылки
                _semaphore.Release();
            }

            // Создание списка задач для параллельной проверки дочерних узлов
            var tasks = new List<Task>();

            // Перебор дочерних узлов текущего узла
            foreach (var child in currentNode.Children)
            {
                // Добавление задачи рекурсивной обработки дочернего узла
                tasks.Add(BuildAndCheckTreeAsync(child, rootUri, maxDepth, timeout));
            }

            // Ожидание завершения всех дочерних задач
            await Task.WhenAll(tasks);
        }

        // Метод извлечения внутренних ссылок из HTML-документа и добавления их в дерево
        private void ExtractInternalLinks(LinkNode parentNode, string html, Uri rootUri)
        {
            // Создание объекта HtmlDocument для парсинга HTML
            var doc = new HtmlDocument();

            // Загрузка HTML-содержимого в документ
            doc.LoadHtml(html);

            // Выборка всех узлов-ссылок с атрибутом href
            var linkNodes = doc.DocumentNode.SelectNodes("//a[@href]");

            // Проверка наличия ссылок в документе
            if (linkNodes == null) return;

            // Формирование базового URI на основе URL родительского узла
            var baseUri = new Uri(parentNode.Url);

            // Перебор всех найденных ссылок
            foreach (var link in linkNodes)
            {
                // Извлечение значения атрибута href с обрезкой пробелов
                string href = link.GetAttributeValue("href", string.Empty).Trim();

                // Проверка на пустые ссылки, якоря и не-HTTP схемы (javascript, mailto, tel)
                if (string.IsNullOrEmpty(href) || href.StartsWith("#") ||
                    href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
                    href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
                    href.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Попытка формирования абсолютного URI из базового и относительной ссылки
                if (Uri.TryCreate(baseUri, href, out Uri absoluteUri))
                {
                    // Проверка схемы и совпадения хоста с корневым URI (внутренний переход)
                    if ((absoluteUri.Scheme == Uri.UriSchemeHttp || absoluteUri.Scheme == Uri.UriSchemeHttps) &&
                        string.Equals(absoluteUri.Host, rootUri.Host, StringComparison.OrdinalIgnoreCase))
                    {
                        // Нормализация абсолютного URL
                        string cleanUrl = NormalizeUrl(absoluteUri);

                        // Проверка уникальности URL и добавление нового узла в дерево
                        if (_discoveredUrls.Add(cleanUrl))
                        {
                            // Добавление дочернего узла с глубиной на единицу больше родительской
                            parentNode.Children.Add(new LinkNode(cleanUrl, parentNode.Depth + 1));
                        }
                    }
                }
            }
        }

        // Метод нормализации URL: удаление фрагмента и завершающего слэша
        private string NormalizeUrl(Uri uri)
        {
            // Получение URL без фрагмента (часть до #)
            string url = uri.GetLeftPart(UriPartial.Query);

            // Удаление завершающего слэша, кроме случая корневого пути
            return url.EndsWith("/") && uri.AbsolutePath != "/" ? url.TrimEnd('/') : url;
        }
    }
}
