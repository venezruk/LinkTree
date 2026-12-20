using HtmlAgilityPack;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml;

namespace LinkTree
{
    public partial class MainWindow : Window
    {
        private static readonly HttpClient _httpClient = new HttpClient();
        // Хранит уже добавленные в дерево URL, чтобы избежать зацикливания
        private HashSet<string> _discoveredUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static readonly SemaphoreSlim _semaphore = new SemaphoreSlim(8);

        public MainWindow()
        {
            InitializeComponent();

            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        }
        private void LinksTreeView_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            DependencyObject source = e.OriginalSource as DependencyObject;
            while (source != null && !(source is TreeViewItem))
            {
                source = VisualTreeHelper.GetParent(source);
            }

            if (source is TreeViewItem item)
            {
                item.Focus();
                item.IsSelected = true;
                e.Handled = true;
            }
        }

        // 2. Копирование только URL через контекстное меню
        private void CopyUrlMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (LinksTreeView.SelectedItem is LinkNode selectedNode)
            {
                Clipboard.SetText(selectedNode.Url);
            }
        }

        // 3. Копирование всей строки (Статус + URL) через контекстное меню
        private void CopyFullLineMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (LinksTreeView.SelectedItem is LinkNode selectedNode)
            {
                Clipboard.SetText($"{selectedNode.StatusText} - {selectedNode.Url}");
            }
        }

        // 4. Копирование URL по нажатию Ctrl + C на выбранной строке
        private void LinksTreeView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (LinksTreeView.SelectedItem is LinkNode selectedNode)
                {
                    Clipboard.SetText(selectedNode.Url);
                    e.Handled = true;
                }
            }
        }
        private (string StatusLabel, Brush Color) EvaluateAvailability(HttpStatusCode code)
        {
            int numericCode = (int)code;

            // 2xx — Ресурс полностью доступен
            if (numericCode >= 200 && numericCode <= 299)
            {
                return ($"Доступен ({numericCode} {code})", Brushes.Green);
            }

            // 3xx — Перенаправление (редирект)
            if (numericCode >= 300 && numericCode <= 399)
            {
                return ($"Редирект ({numericCode} {code})", Brushes.DodgerBlue);
            }

            // 4xx — Ошибка клиента (404 Не найдено, 403 Доступ запрещен и т.д.)
            if (numericCode >= 400 && numericCode <= 499)
            {
                string reason = code switch
                {
                    HttpStatusCode.NotFound => "Не найден",
                    HttpStatusCode.Forbidden => "Доступ запрещен",
                    HttpStatusCode.Unauthorized => "Требуется авторизация",
                    HttpStatusCode.TooManyRequests => "Слишком много запросов",
                    _ => "Недоступен (ошибка клиента)"
                };
                return ($"{reason} ({numericCode})", Brushes.Red);
            }

            // 5xx — Ошибка на стороне сервера (500, 502, 503, 504)
            if (numericCode >= 500 && numericCode <= 599)
            {
                return ($"Ошибка сервера ({numericCode} {code})", Brushes.DarkRed);
            }

            return ($"Неизвестный статус ({numericCode})", Brushes.Gray);
        }

        private async void BtnStart_Click(object sender, RoutedEventArgs e)
        {
            if (!Uri.TryCreate(TxtUrl.Text.Trim(), UriKind.Absolute, out Uri rootUri))
            {
                MessageBox.Show("Укажите корректный URL (с http:// или https://)", "Ошибка ввода ссылки", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!int.TryParse(TxtDepth.Text, out int maxDepth) || maxDepth < 0)
            {
                MessageBox.Show("Глубина должна быть целым числом >= 0", "Ошибка ввода значения глубины", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!int.TryParse(TxtTimeout.Text, out int timeoutSec) || timeoutSec <= 0)
            {
                MessageBox.Show("Таймаут должен быть больше 0 секунд", "Ошибка ввода значения таймаута", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            BtnStart.IsEnabled = false;
            _discoveredUrls.Clear();

            string normalizedRoot = NormalizeUrl(rootUri);
            _discoveredUrls.Add(normalizedRoot);

            var rootNode = new LinkNode(normalizedRoot, 0);
            LinksTreeView.ItemsSource = new ObservableCollection<LinkNode> { rootNode };

            TimeSpan timeout = TimeSpan.FromSeconds(timeoutSec);

            // 1. Строим дерево ссылок и одновременно проверяем доступность
            await BuildAndCheckTreeAsync(rootNode, rootUri, maxDepth, timeout);

            BtnStart.IsEnabled = true;
            MessageBox.Show("Сканирование и проверка завершены!", "Успешное сканирование", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async Task BuildAndCheckTreeAsync(LinkNode currentNode, Uri rootUri, int maxDepth, TimeSpan timeout)
        {
            // Ждем свободный "слот" из 8 возможных потоков
            await _semaphore.WaitAsync();
            try
            {
                currentNode.StatusText = "Проверка...";

                using (var cts = new CancellationTokenSource(timeout))
                {
                    try
                    {
                        using (HttpResponseMessage response = await _httpClient.GetAsync(currentNode.Url, cts.Token))
                        {
                            var availability = EvaluateAvailability(response.StatusCode);
                            currentNode.StatusText = availability.StatusLabel;
                            currentNode.StatusColor = availability.Color;

                            // Парсим вложенные ссылки только если страница реально доступна (2xx)
                            if (response.IsSuccessStatusCode &&
                                currentNode.Depth < maxDepth &&
                                response.Content.Headers.ContentType?.MediaType == "text/html")
                            {
                                string html = await response.Content.ReadAsStringAsync();

                                // Обязательно оставляем Dispatcher.Invoke для работы с деревом из разных потоков
                                Application.Current.Dispatcher.Invoke(() =>
                                {
                                    ExtractInternalLinks(currentNode, html, rootUri);
                                });
                            }
                        }
                    }
                    catch (TaskCanceledException)
                    {
                        currentNode.StatusText = "Недоступен (Таймаут)";
                        currentNode.StatusColor = Brushes.DarkOrange;
                    }
                    catch (Exception ex)
                    {
                        currentNode.StatusText = $"Недоступен ({ex.Message})";
                        currentNode.StatusColor = Brushes.Red;
                    }
                }
            }
            finally
            {
                // Освобождаем слот для следующей ссылки
                _semaphore.Release();
            }

            // Запускаем проверку всех дочерних ссылок параллельно
            var tasks = new List<Task>();
            foreach (var child in currentNode.Children)
            {
                tasks.Add(BuildAndCheckTreeAsync(child, rootUri, maxDepth, timeout));
            }
            await Task.WhenAll(tasks);
        }

        private void ExtractInternalLinks(LinkNode parentNode, string html, Uri rootUri)
        {
            var doc = new HtmlDocument();
            doc.LoadHtml(html);

            var linkNodes = doc.DocumentNode.SelectNodes("//a[@href]");
            if (linkNodes == null) return;

            var baseUri = new Uri(parentNode.Url);

            foreach (var link in linkNodes)
            {
                string href = link.GetAttributeValue("href", string.Empty).Trim();

                // Пропускаем якоря и не-HTTP схемы
                if (string.IsNullOrEmpty(href) || href.StartsWith("#") ||
                    href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
                    href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
                    href.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (Uri.TryCreate(baseUri, href, out Uri absoluteUri))
                {
                    // Проверяем схему (только http/https) и совпадение домена (внутренний переход)
                    if ((absoluteUri.Scheme == Uri.UriSchemeHttp || absoluteUri.Scheme == Uri.UriSchemeHttps) &&
                        string.Equals(absoluteUri.Host, rootUri.Host, StringComparison.OrdinalIgnoreCase))
                    {
                        string cleanUrl = NormalizeUrl(absoluteUri);

                        // Добавляем в дерево только уникальные ссылки
                        if (_discoveredUrls.Add(cleanUrl))
                        {
                            parentNode.Children.Add(new LinkNode(cleanUrl, parentNode.Depth + 1));
                        }
                    }
                }
            }
        }

        private string NormalizeUrl(Uri uri)
        {
            // Убираем якорь (#fragment) и приводим к единому виду без завершающего слэша
            string url = uri.GetLeftPart(UriPartial.Query);
            return url.EndsWith("/") && uri.AbsolutePath != "/" ? url.TrimEnd('/') : url;
        }
    }
}
