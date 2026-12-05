using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using InvAuto.Core.SheetMetal;
using InvAuto.Core.Sorting;

namespace InvAuto.Features.SheetMetal
{
    // Колонки списка деталей и сортировка как в проводнике.
    public partial class SheetMetalWindow
    {
        private void BuildPartColumns()
        {
            PartsGrid.Columns.Clear();
            _columnIds.Clear();

            _checkColumn = new DataGridTemplateColumn
            {
                // Значок вместо пустого заголовка: видно, что это колонка отметки, и по ней можно сортировать.
                Header = new TextBlock
                {
                    Text = "\uE73E",
                    FontFamily = (FontFamily)FindResource("IconFont"),
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = "Отметка для выгрузки (пробел — отметить выделенные строки)"
                },
                CellTemplate = (DataTemplate)FindResource("CheckCell"),
                Width = 42,
                CanUserReorder = false,
                CanUserResize = false,
                SortMemberPath = nameof(PartRow.IsChecked)
            };
            PartsGrid.Columns.Add(_checkColumn);

            foreach (string id in _viewSettings.Columns)
            {
                var column = CreateColumn(id);
                if (column == null)
                    continue;
                _columnIds[column] = id;
                PartsGrid.Columns.Add(column);
            }

            PartsGrid.RowHeight = _viewSettings.Columns.Any(PartColumns.IsImage) ? 56 : 26;
            ApplySort();
        }

        private DataGridColumn CreateColumn(string id)
        {
            if (id.StartsWith(PartColumns.PropertyPrefix, StringComparison.Ordinal))
            {
                string name = id.Substring(PartColumns.PropertyPrefix.Length);
                return new DataGridTextColumn
                {
                    Header = name,
                    Binding = new Binding(".") { Converter = CustomPropertyConverter.Instance, ConverterParameter = name },
                    Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                    MinWidth = 60,
                    SortMemberPath = id,
                    ElementStyle = TextStyle(false)
                };
            }

            string header = PartColumns.All.FirstOrDefault(c => c.Id == id).Header;
            switch (id)
            {
                case PartColumns.Flat: return TemplateColumn(header, "FlatCell", 112, nameof(PartRow.HasFlatPattern));
                case PartColumns.Thumbnail: return TemplateColumn(header, "ThumbnailCell", 80, null);
                case PartColumns.FlatState: return TemplateColumn(header, "FlatStateCell", 120, nameof(PartRow.HasFlatPattern));
                case PartColumns.Status: return TemplateColumn(header, "StatusCell", new DataGridLength(1.2, DataGridLengthUnitType.Star), nameof(PartRow.Status));
                case PartColumns.FileName: return TextColumn(header, nameof(PartRow.FileName), Star(1.3));
                case PartColumns.PartNumber: return TextColumn(header, nameof(PartRow.PartNumber), Star(1.2));
                case PartColumns.Description: return TextColumn(header, nameof(PartRow.Description), Star(1.4));
                case PartColumns.Material: return TextColumn(header, nameof(PartRow.Material), Star(1));
                case PartColumns.FilePath: return TextColumn(header, nameof(PartRow.FilePath), Star(2));
                case PartColumns.Bends: return TextColumn(header, nameof(PartRow.BendSummary), Star(1.1));
                case PartColumns.LibraryMaterial: return TemplateColumn(header, "LibraryMaterialCell", Star(1.2), nameof(PartRow.LibraryMaterialText));
                case PartColumns.Area: return TextColumn(header, nameof(PartRow.AreaM2), 100, "0.####", right: true);
                case PartColumns.Mass: return TextColumn(header, nameof(PartRow.Mass), 90, "0.###", right: true);
                case PartColumns.TotalMass: return TextColumn(header, nameof(PartRow.TotalMass), 130, "0.##", right: true);
                case PartColumns.CutLength: return TextColumn(header, nameof(PartRow.CutLengthM), 110, "0.##", right: true);
                case PartColumns.Pierces: return TextColumn(header, nameof(PartRow.Pierces), 80, right: true);
                case PartColumns.Check: return TemplateColumn(header, "PreflightCell", Star(1.3), nameof(PartRow.CheckRank));
                case PartColumns.Thickness: return TextColumn(header, nameof(PartRow.Thickness), 90, "0.##", right: true);
                case PartColumns.FlatSize: return TextColumn(header, nameof(PartRow.FlatSize), 150);
                case PartColumns.Quantity: return TextColumn(header, nameof(PartRow.Quantity), 90, right: true);
                case PartColumns.Total: return TextColumn(header, nameof(PartRow.Total), 110, right: true);
                default: return null;
            }
        }

        private static DataGridLength Star(double value) => new DataGridLength(value, DataGridLengthUnitType.Star);

        private DataGridColumn TemplateColumn(string header, string templateKey, DataGridLength width, string sortPath) =>
            new DataGridTemplateColumn
            {
                Header = header,
                CellTemplate = (DataTemplate)FindResource(templateKey),
                Width = width,
                MinWidth = 50,
                SortMemberPath = sortPath,
                CanUserSort = sortPath != null
            };

        private static DataGridColumn TextColumn(string header, string path, DataGridLength width, string format = null, bool right = false) =>
            new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(path) { StringFormat = format },
                Width = width,
                MinWidth = 50,
                ElementStyle = TextStyle(right)
            };

        private static Style TextStyle(bool right)
        {
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center));
            if (right)
                style.Setters.Add(new Setter(HorizontalAlignmentProperty, HorizontalAlignment.Right));
            return style;
        }

        /// <summary>Значение, по которому сортируется колонка; null — колонка не сортируется.</summary>
        private static Func<PartRow, object> SortKey(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;
            if (id.StartsWith(PartColumns.PropertyPrefix, StringComparison.Ordinal))
            {
                string name = id.Substring(PartColumns.PropertyPrefix.Length);
                return r => r.Property(name);
            }
            switch (id)
            {
                case PartColumns.Checked: return r => r.IsChecked;
                case PartColumns.FileName: return r => r.FileName;
                case PartColumns.PartNumber: return r => r.PartNumber;
                case PartColumns.Description: return r => r.Description;
                case PartColumns.Material: return r => r.Material;
                case PartColumns.FilePath: return r => r.FilePath;
                case PartColumns.Bends: return r => r.BendSummary;
                case PartColumns.LibraryMaterial: return r => r.MaterialMissing ? null : r.LibraryMaterialText;
                case PartColumns.Area: return r => r.AreaM2;
                case PartColumns.Mass: return r => r.Mass;
                case PartColumns.TotalMass: return r => r.TotalMass;
                case PartColumns.CutLength: return r => r.CutLengthM;
                case PartColumns.Pierces: return r => r.Pierces;
                // Сначала нормальные, потом с предупреждениями, потом с ошибками (по убыванию — наоборот).
                case PartColumns.Check: return r => r.CheckRank;
                case PartColumns.Status: return r => r.Status;
                case PartColumns.Thickness: return r => r.Thickness;
                case PartColumns.Quantity: return r => r.Quantity;
                case PartColumns.Total: return r => r.Total;
                case PartColumns.Flat:
                case PartColumns.FlatState: return r => r.HasFlatPattern;
                // Габариты — по большей стороне, при равенстве — по меньшей.
                case PartColumns.FlatSize: return r => PartSortKeys.FlatSize(r.FlatLength, r.FlatWidth);
                default: return null;
            }
        }

        private static string SortTitle(string id)
        {
            if (id == PartColumns.Checked)
                return "Отметка";
            if (id.StartsWith(PartColumns.PropertyPrefix, StringComparison.Ordinal))
                return id.Substring(PartColumns.PropertyPrefix.Length);
            return PartColumns.All.FirstOrDefault(c => c.Id == id).Header ?? id;
        }

        private string ColumnId(DataGridColumn column) =>
            column == _checkColumn ? PartColumns.Checked : _columnIds.TryGetValue(column, out string id) ? id : null;

        /// <summary>Щелчок по заголовку: та же колонка — смена направления, другая — по возрастанию. Как в проводнике.</summary>
        private void OnPartsSorting(object sender, DataGridSortingEventArgs e)
        {
            e.Handled = true; // стандартная сортировка WPF не умеет «Деталь 2 раньше Деталь 10»
            string id = ColumnId(e.Column);
            if (SortKey(id) == null)
                return;
            SetSort(id, id == _viewSettings.SortColumn ? !_viewSettings.SortDescending : false);
        }

        private void SetSort(string id, bool descending)
        {
            _viewSettings.SortColumn = id ?? string.Empty;
            _viewSettings.SortDescending = descending;
            ApplySort();
            SaveViewSettings();
            if (PartsGrid.SelectedItem != null)
                PartsGrid.ScrollIntoView(PartsGrid.SelectedItem);
        }

        private void ApplySort()
        {
            string id = _viewSettings.SortColumn;
            var key = SortKey(id);
            if (_rowsView is ListCollectionView view)
                view.CustomSort = key == null ? null : new RowComparer(key, _viewSettings.SortDescending);

            foreach (var column in PartsGrid.Columns)
                column.SortDirection = key != null && ColumnId(column) == id
                    ? _viewSettings.SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending
                    : (ListSortDirection?)null;
        }

        /// <summary>Меню «Сортировка»: по какой колонке и в каком порядке — как «Сортировать» в проводнике.</summary>
        private void OnSortMenu(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = SortButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            string current = _viewSettings.SortColumn;

            var ids = PartColumns.All.Select(c => c.Id)
                .Where(id => SortKey(id) != null && id != PartColumns.Flat)
                .Concat(_viewSettings.Columns.Where(id => id.StartsWith(PartColumns.PropertyPrefix, StringComparison.Ordinal)))
                .Concat(new[] { PartColumns.Checked });
            foreach (string id in ids)
            {
                var item = new MenuItem { Header = SortTitle(id), IsCheckable = true, IsChecked = id == current };
                item.Click += (s, a) => SetSort(id, id == current && _viewSettings.SortDescending);
                menu.Items.Add(item);
            }

            menu.Items.Add(new Separator());
            bool sorted = SortKey(current) != null;
            var ascending = new MenuItem { Header = "По возрастанию", IsCheckable = true, IsEnabled = sorted, IsChecked = sorted && !_viewSettings.SortDescending };
            ascending.Click += (s, a) => SetSort(current, false);
            var descending = new MenuItem { Header = "По убыванию", IsCheckable = true, IsEnabled = sorted, IsChecked = sorted && _viewSettings.SortDescending };
            descending.Click += (s, a) => SetSort(current, true);
            menu.Items.Add(ascending);
            menu.Items.Add(descending);

            menu.Items.Add(new Separator());
            var none = new MenuItem { Header = "Без сортировки (порядок добавления)", IsCheckable = true, IsChecked = !sorted };
            none.Click += (s, a) => SetSort(string.Empty, false);
            menu.Items.Add(none);

            menu.IsOpen = true;
        }

        /// <summary>Сравнение строк по ключу колонки; при равенстве — по имени файла и пути, чтобы порядок был устойчивым.</summary>
        private sealed class RowComparer : System.Collections.IComparer
        {
            private readonly Func<PartRow, object> _key;
            private readonly bool _descending;

            public RowComparer(Func<PartRow, object> key, bool descending)
            {
                _key = key;
                _descending = descending;
            }

            public int Compare(object x, object y)
            {
                var a = (PartRow)x;
                var b = (PartRow)y;
                int result = SortValues.Compare(_key(a), _key(b), _descending);
                if (result == 0)
                    result = NaturalComparer.Instance.Compare(a.FileName, b.FileName);
                if (result == 0)
                    result = StringComparer.OrdinalIgnoreCase.Compare(a.FilePath, b.FilePath);
                return result;
            }
        }

        private void OnColumnReordered(object sender, DataGridColumnEventArgs e)
        {
            _viewSettings.Columns = PartsGrid.Columns
                .Where(c => _columnIds.ContainsKey(c))
                .OrderBy(c => c.DisplayIndex)
                .Select(c => _columnIds[c])
                .ToList();
        }

        private void OnColumns(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = ColumnsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };

            foreach (var (id, header) in PartColumns.All)
                menu.Items.Add(ColumnMenuItem(id, header));

            menu.Items.Add(new Separator());
            var properties = new MenuItem { Header = "Свойства iProperties" };
            var names = _originals.Values
                .SelectMany(p => p.CustomProperties.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            foreach (string name in names)
                properties.Items.Add(ColumnMenuItem(PartColumns.PropertyPrefix + name, name));
            if (names.Count == 0)
                properties.Items.Add(new MenuItem { Header = "В деталях нет пользовательских свойств", IsEnabled = false });
            menu.Items.Add(properties);

            menu.Items.Add(new Separator());
            var reset = new MenuItem { Header = "Колонки по умолчанию" };
            reset.Click += (s, a) =>
            {
                _viewSettings.ResetColumns();
                ColumnsChanged();
            };
            menu.Items.Add(reset);

            menu.IsOpen = true;
        }

        private MenuItem ColumnMenuItem(string id, string header)
        {
            var item = new MenuItem
            {
                Header = header,
                IsCheckable = true,
                IsChecked = _viewSettings.Columns.Contains(id),
                StaysOpenOnClick = true
            };
            item.Click += (s, a) =>
            {
                if (item.IsChecked && !_viewSettings.Columns.Contains(id))
                    _viewSettings.Columns.Add(id);
                else
                    _viewSettings.Columns.Remove(id);
                ColumnsChanged();
            };
            return item;
        }

        private void ColumnsChanged()
        {
            BuildPartColumns();
            SaveViewSettings();
        }

        /// <summary>Значение пользовательского свойства для колонки "prop:Имя".</summary>
        private sealed class CustomPropertyConverter : IValueConverter
        {
            public static readonly CustomPropertyConverter Instance = new CustomPropertyConverter();

            public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
                (value as PartRow)?.Property((string)parameter) ?? string.Empty;

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
                throw new NotSupportedException();
        }
    }
}
