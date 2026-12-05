using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using InvAuto.Core.Bends;
using InvAuto.Core.Export;
using InvAuto.Core.Flat;
using InvAuto.Core.Marking;
using InvAuto.Core.Materials;
using InvAuto.Core.Preview;
using InvAuto.Core.Settings;
using InvAuto.Core.SheetMetal;
using InvAuto.Core.Structure;
using InvAuto.Core.Preflight;
using InvAuto.Framework;
using InvAuto.InventorApi;

namespace InvAuto.Features.SheetMetal
{
    /// <summary>
    /// Окно «Листовые детали»: слева дерево состава изделия, в центре список деталей, собранный пользователем,
    /// справа — свойства выбранной детали. Сверху лента команд в стиле Inventor.
    /// </summary>
    /// <remarks>
    /// Класс разбит на части по темам: здесь — поля, конструктор, дерево состава, панель свойств и настройки вида;
    /// .List — список и отметка; .Columns — колонки и сортировка; .Flats — развертки и окно просмотра;
    /// .Bends — линии гиба; .Marking — маркировка и поворот; .Export — выгрузка; .Preflight — проверка;
    /// .Report — ведомость; .Materials — материалы; .Settings — диалоги настроек.
    /// Логика без WPF и Inventor (тексты, расчёты, правила) — в InvAuto.Core, под тестами.
    /// </remarks>
    public partial class SheetMetalWindow : Window
    {
        public const string ExportSettingsKey = "SheetMetal.Export";
        public const string ViewSettingsKey = "SheetMetal.View";
        public const string BendSettingsKey = "SheetMetal.Bends";

        private readonly FeatureContext _context;
        private readonly Inventor.Document _document;
        // Не readonly: после сброса в «Настройках InvAuto» перечитываются из файла.
        private FlatPatternExportSettings _exportSettings;
        private SheetMetalViewSettings _viewSettings;
        private BendSettings _bendSettings;
        private MarkingSettings _markingSettings;
        private FlatRotationSettings _rotationSettings;

        private readonly FlatTree<TreeRow> _tree = new FlatTree<TreeRow>();
        private readonly ObservableCollection<PartRow> _rows = new ObservableCollection<PartRow>();
        private readonly ICollectionView _rowsView;
        private readonly Dictionary<DataGridColumn, string> _columnIds = new Dictionary<DataGridColumn, string>();

        // Состояние, которое должно переживать переключение узлов дерева.
        // По умолчанию детали не отмечены: помним только отмеченные пользователем.
        private readonly HashSet<string> _checked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ExportResult> _results = new Dictionary<string, ExportResult>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ImageSource> _thumbnails = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FlatPreview> _flatPreviews = new Dictionary<string, FlatPreview>(StringComparer.OrdinalIgnoreCase);

        private AssemblyStructure _structure;
        private Dictionary<string, SheetMetalPart> _originals;

        /// <summary>Листовые детали изделия с количеством на всё изделие — из них собирается список.</summary>
        private Dictionary<string, SheetMetalPart> _productParts = new Dictionary<string, SheetMetalPart>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Детали, которые пользователь добавил в список (средняя панель).</summary>
        private readonly WorkList _list = new WorkList();

        private DataGridColumn _checkColumn;
        private AppSettings _appSettings;

        // Библиотека материалов (отдельный файл, не очищается) и материалы, назначенные деталям вручную.
        private readonly MaterialLibraryStore _materialStore;
        private MaterialLibrary _library = new MaterialLibrary();
        private string _libraryError;
        private MaterialAssignments _assignments;

        // Проверка перед выгрузкой: параметры и отложенный пересчёт (один раз после серии изменений).
        private PreflightSettings _preflightSettings;
        private PreflightDismissals _dismissals;
        private bool _checksScheduled;
        private int _previewGeneration;
        private bool _busy;
        private bool _cancelRequested;
        private FlatPreviewService _flatService;
        private string _lastOutputFolder;

        public SheetMetalWindow(FeatureContext context, Inventor.Document document, AssemblyStructure structure)
        {
            InitializeComponent();

            _context = context;
            _document = document;
            _exportSettings = context.Settings.Load<FlatPatternExportSettings>(ExportSettingsKey);
            _viewSettings = context.Settings.Load<SheetMetalViewSettings>(ViewSettingsKey);
            _viewSettings.Normalize();
            _bendSettings = context.Settings.Load<BendSettings>(BendSettingsKey);
            _markingSettings = context.Settings.Load<MarkingSettings>(MarkingSettings.Key);
            _rotationSettings = context.Settings.Load<FlatRotationSettings>(FlatRotationSettings.Key);

            Title = $"Листовые детали — {AssemblyName}";
            ApplyViewSettings();

            TreeGrid.ItemsSource = _tree.Rows;
            _rowsView = CollectionViewSource.GetDefaultView(_rows);
            _rowsView.Filter = FilterRow;
            PartsGrid.ItemsSource = _rowsView;
            ProductQuantityBox.Text = Math.Max(1, _exportSettings.QuantityMultiplier).ToString(CultureInfo.InvariantCulture);

            BuildPartColumns();
            _appSettings = LoadAppSettings();
            _materialStore = new MaterialLibraryStore(context.Settings.Folder, context.Log);
            _preflightSettings = LoadPreflightSettings();
            _dismissals = context.Settings.Load<PreflightDismissals>(PreflightDismissals.Key);
            LoadMaterials();
            CleanupFlatCache();
            LoadStructure(structure);
            RestoreSavedList();
            Closing += OnWindowClosing;

            // Необработанное исключение в обработчике окна ушло бы в диспетчер Inventor и могло уронить его.
            // Пока окно открыто, перехватываем, пишем в лог и показываем сообщение.
            // Сама ошибка перехватывается и показывается ErrorGuard; окно только снимает «занято».
            ErrorGuard.Failed += OnFailed;
            Closed += (s, e) => ErrorGuard.Failed -= OnFailed;
        }

        private string AssemblyName => string.IsNullOrEmpty(_document.FullFileName)
            ? _document.DisplayName
            : Path.GetFileNameWithoutExtension(_document.FullFileName);

        private string DefaultOutputFolder => ExportNaming.DefaultOutputFolder(
            _document.FullFileName, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));

        private string OutputFolder => ExportNaming.OutputFolder(_exportSettings, DefaultOutputFolder);

        private int ProductQuantity => Core.SheetMetal.ProductQuantity.Normalize(_exportSettings.QuantityMultiplier);

        private void LoadStructure(AssemblyStructure structure)
        {
            _structure = structure;
            _originals = new[] { structure.Root }.Concat(structure.Root.Descendants())
                .Where(n => n.SheetMetal != null)
                .GroupBy(n => n.FullFileName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().SheetMetal, StringComparer.OrdinalIgnoreCase);

            _productParts = structure.Root.CollectSheetMetal()
                .ToDictionary(p => p.FullFileName, StringComparer.OrdinalIgnoreCase);

            _tree.Load(new TreeRow(structure.Root, 0, _list.Contains), expandLevels: 1);
            TreeGrid.SelectedItem = _tree.Root;

            // После обновления состава в списке остаются только детали, которые ещё есть в изделии.
            int gone = _list.Retain(_productParts.ContainsKey);
            RebuildRows();

            SetStatus(DefaultStatus() + (gone > 0 ? $" · убрано из списка (больше нет в изделии): {gone}" : string.Empty));
        }

        private string DefaultStatus() =>
            PartListText.Structure(_originals.Count, _originals.Values.Count(p => !p.HasFlatPattern), _list.Count == 0);

        private void OnTreeToggle(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is TreeRow row)
                _tree.Toggle(row);
            e.Handled = true;
        }

        private void OnExpandAll(object sender, RoutedEventArgs e) => _tree.ExpandAll();

        private void OnCollapseAll(object sender, RoutedEventArgs e)
        {
            _tree.CollapseAll();
            if (!(TreeGrid.SelectedItem is TreeRow row) || !_tree.Rows.Contains(row))
                TreeGrid.SelectedItem = _tree.Root;
        }

        private void OnRefresh(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                _thumbnails.Clear();
                _flatPreviews.Clear();
                LoadStructure(AssemblyScanner.Scan(_document));
            }
            catch (Exception ex)
            {
                _context.Log.Error("Не удалось обновить состав", ex);
                ShowError("Не удалось обновить состав: " + ex.Message);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        private void OnPartSelectionChanged(object sender, SelectionChangedEventArgs e) =>
            ShowDetails(PartsGrid.SelectedItems.Count == 1 ? PartsGrid.SelectedItem as PartRow : null);

        private void ShowDetails(PartRow row)
        {
            Details.DataContext = row;
            DetailsHint.Visibility = row == null ? Visibility.Visible : Visibility.Collapsed;
            DetailsContent.Visibility = row == null ? Visibility.Collapsed : Visibility.Visible;
            if (row == null)
            {
                PropertiesTable.Clear();
                return;
            }

            if (_viewSettings.ShowDetails && !_busy)
                LoadCachedPreview(row);

            PartDetails.Fill(PropertiesTable, row, key => _bendSettings.HasLineOverride(row.Part.FullFileName, key), SetDismissed);
        }

        private void OnToggleDetails(object sender, RoutedEventArgs e)
        {
            _viewSettings.ShowDetails = DetailsToggle.IsChecked == true;
            ApplyDetailsVisibility();
            if (_viewSettings.ShowDetails && PartsGrid.SelectedItem is PartRow row)
                ShowDetails(row);
        }

        private void ApplyDetailsVisibility()
        {
            bool show = _viewSettings.ShowDetails;
            DetailsToggle.IsChecked = show;
            DetailsPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            DetailsSplitter.Visibility = DetailsPanel.Visibility;
            DetailsColumn.Width = show ? new GridLength(Math.Max(220, _viewSettings.DetailsWidth)) : new GridLength(0);
        }

        private void SetBusy(bool busy, int steps)
        {
            _busy = busy;
            if (busy)
                _cancelRequested = false; // сбрасываем в начале операции, чтобы итог мог сообщить «остановлено»
            CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            Mouse.OverrideCursor = busy ? Cursors.Wait : null;
            Body.IsEnabled = !busy;
            Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            Progress.Maximum = Math.Max(1, steps);
            Progress.Value = 0;
        }

        /// <summary>Свёрнутые группы таблицы свойств — общие для панели и окна просмотра.</summary>
        private readonly HashSet<string> _collapsedDetails = new HashSet<string>(StringComparer.Ordinal);

        private void ApplyViewSettings()
        {
            _collapsedDetails.Clear();
            _collapsedDetails.UnionWith(_viewSettings.CollapsedDetails ?? new List<string>());
            PropertiesTable.CollapsedSections = _collapsedDetails;

            RibbonTabs.SelectedIndex = Math.Max(0, Math.Min(RibbonTabs.Items.Count - 1, _viewSettings.RibbonTab));

            // Не больше рабочей области экрана: на ноутбуке окно не должно уходить за край.
            var area = SystemParameters.WorkArea;
            Width = Math.Max(MinWidth, Math.Min(area.Width, _viewSettings.WindowWidth));
            Height = Math.Max(MinHeight, Math.Min(area.Height, _viewSettings.WindowHeight));
            if (_viewSettings.Maximized)
                WindowState = WindowState.Maximized;
            TreeColumn.Width = new GridLength(Math.Max(220, _viewSettings.TreeWidth));
            ApplyDetailsVisibility();
        }

        private void SaveViewSettings()
        {
            try
            {
                _context.Settings.Save(ViewSettingsKey, _viewSettings);
            }
            catch (Exception ex)
            {
                _context.Log.Error("Не удалось сохранить настройки вида", ex);
            }
        }

        private void OnWindowClosing(object sender, CancelEventArgs e)
        {
            if (_busy)
            {
                e.Cancel = true;
                return;
            }

            _previewGeneration++;
            _viewSettings.Maximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal)
            {
                _viewSettings.WindowWidth = ActualWidth;
                _viewSettings.WindowHeight = ActualHeight;
            }
            _viewSettings.TreeWidth = TreeColumn.ActualWidth;
            if (_viewSettings.ShowDetails)
                _viewSettings.DetailsWidth = DetailsColumn.ActualWidth;
            _viewSettings.RibbonTab = RibbonTabs.SelectedIndex;
            _viewSettings.CollapsedDetails = _collapsedDetails.OrderBy(k => k, StringComparer.Ordinal).ToList();
            SaveViewSettings();
            SaveList();
        }

        private string AssemblyPath => _document.FullFileName ?? string.Empty;

        /// <summary>Восстанавливает список этой сборки, если включено запоминание.</summary>
        private void RestoreSavedList()
        {
            if (!_appSettings.RememberPartLists || AssemblyPath.Length == 0)
                return;
            try
            {
                var saved = _context.Settings.Load<SavedPartLists>(SavedPartLists.Key).Get(AssemblyPath);
                var present = saved.Where(_productParts.ContainsKey).ToList();
                if (present.Count == 0)
                    return;
                _list.Add(present);
                RebuildRows();
                int missing = saved.Count - present.Count;
                SetStatus(PartListText.Restored(present.Count, missing));
            }
            catch (Exception ex)
            {
                _context.Log.Warn("Не удалось восстановить список деталей: " + ex.Message);
            }
        }

        private void SaveList()
        {
            if (!_appSettings.RememberPartLists || AssemblyPath.Length == 0)
                return;
            try
            {
                var lists = _context.Settings.Load<SavedPartLists>(SavedPartLists.Key);
                lists.Set(AssemblyPath, _list.Items, DateTime.UtcNow);
                _context.Settings.Save(SavedPartLists.Key, lists);
            }
            catch (Exception ex)
            {
                _context.Log.Warn("Не удалось сохранить список деталей: " + ex.Message);
            }
        }

        private void OnFailed(Exception exception)
        {
            if (_busy)
                SetBusy(false, 0);
        }

        private void SetStatus(string text) => StatusText.Text = text;

        private void ShowError(string text) =>
            MessageBox.Show(this, text, "InvAuto", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
