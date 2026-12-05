using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InvAuto.Core.Export;
using InvAuto.Core.SheetMetal;

namespace InvAuto.Features.SheetMetal
{
    // Список деталей: добавление из дерева, удаление, отметка, поиск, счётчик.
    public partial class SheetMetalWindow
    {
        private PartRow CreateRow(SheetMetalPart part)
        {
            var row = new PartRow(part, ProductQuantity) { IsChecked = _checked.Contains(part.FullFileName) };
            ApplyBends(row);
            ApplyMarking(row);
            row.ApplyRotation(_rotationSettings.For(part.FullFileName));
            ApplyMaterial(row);
            if (_results.TryGetValue(part.FullFileName, out var result))
                row.ApplyResult(result);
            if (_thumbnails.TryGetValue(part.FullFileName, out var thumbnail))
            {
                row.Thumbnail = thumbnail;
                row.ThumbnailLoaded = true;
            }
            if (_flatPreviews.TryGetValue(part.FullFileName, out var preview))
                row.ApplyPreview(preview);
            row.PropertyChanged += OnRowPropertyChanged;
            return row;
        }

        /// <summary>Строки заново по списку (после обновления состава или выгрузки); выделение сохраняется.</summary>
        private void RebuildRows()
        {
            var selected = new HashSet<string>(SelectedRows.Select(r => r.Part.FullFileName), StringComparer.OrdinalIgnoreCase);
            foreach (var row in _rows)
                row.PropertyChanged -= OnRowPropertyChanged;
            _rows.Clear();

            foreach (string path in _list.Items)
                if (_productParts.TryGetValue(path, out var part))
                    _rows.Add(CreateRow(part));

            foreach (var row in _rows.Where(r => selected.Contains(r.Part.FullFileName)))
                PartsGrid.SelectedItems.Add(row);
            ListChanged();
            StartPreviewLoading();
        }

        /// <summary>Добавляет детали в конец списка; уже добавленные пропускаются. source — что добавляли, для сообщения.</summary>
        private void AddToList(IEnumerable<SheetMetalPart> parts, string source)
        {
            var known = parts.Where(p => _productParts.ContainsKey(p.FullFileName)).ToList();
            var (added, already) = _list.Add(known.Select(p => p.FullFileName));

            var newRows = added.Select(path => CreateRow(_productParts[path])).ToList();
            foreach (var row in newRows)
                _rows.Add(row);

            if (newRows.Count > 0)
            {
                PartsGrid.SelectedItems.Clear();
                foreach (var row in newRows)
                    PartsGrid.SelectedItems.Add(row);
                PartsGrid.ScrollIntoView(newRows[0]);
                StartPreviewLoading();
            }
            ListChanged();

            SetStatus(PartListText.Added(source, known.Count, newRows.Count, already));
        }

        private void RemoveFromList(IReadOnlyList<PartRow> rows)
        {
            if (_busy || rows.Count == 0)
                return;

            // После удаления выделяется строка, стоявшая на месте первой удалённой, — как в проводнике.
            var before = VisibleRows.ToList();
            _list.Remove(rows.Select(r => r.Part.FullFileName));
            foreach (var row in rows)
            {
                row.PropertyChanged -= OnRowPropertyChanged;
                _checked.Remove(row.Part.FullFileName);
                _rows.Remove(row);
            }

            var visible = VisibleRows.ToList();
            int index = ListSelection.AfterRemoval(before, rows, visible.Count);
            if (index >= 0)
            {
                var next = visible[index];
                PartsGrid.SelectedItem = next;
                PartsGrid.ScrollIntoView(next);
            }
            ListChanged();
            SetStatus($"Удалено из списка: {rows.Count}");
        }

        private void ListChanged()
        {
            foreach (var node in _tree.Rows)
                node.RefreshListMark();
            PartsTitle.Text = "Список деталей";
            EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateCounter();
            if (PartsGrid.SelectedItem == null)
                ShowDetails(null);
            ScheduleChecks();
        }

        private List<TreeRow> SelectedTreeRows => TreeGrid.SelectedItems.Cast<TreeRow>().ToList();

        private void AddTreeNodes(IReadOnlyList<TreeRow> nodes)
        {
            if (_busy || nodes.Count == 0)
                return;
            var parts = nodes.SelectMany(n => n.Node.CollectSheetMetal()).ToList();
            AddToList(parts, nodes.Count == 1 ? nodes[0].Title : $"выделенные узлы ({nodes.Count})");
        }

        private void OnAddSelected(object sender, RoutedEventArgs e) => AddTreeNodes(SelectedTreeRows);

        private void OnAddAll(object sender, RoutedEventArgs e)
        {
            if (_busy || _structure == null)
                return;
            AddToList(_structure.Root.CollectSheetMetal(), "всё изделие");
        }

        private void OnRemoveSelected(object sender, RoutedEventArgs e) => RemoveFromList(SelectedRows);

        private void OnClearList(object sender, RoutedEventArgs e)
        {
            if (_busy || _rows.Count == 0)
                return;
            if (MessageBox.Show(this, $"Убрать из списка все детали ({_rows.Count})?\n\nФайлы деталей и выгруженные DXF не затрагиваются.",
                    "InvAuto", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            RemoveFromList(_rows.ToList());
            SetStatus("Список очищен");
        }

        private void OnTreeDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // Двойной щелчок по строке дерева (но не по стрелке раскрытия и не по заголовку) — добавить узел.
            var element = e.OriginalSource as DependencyObject;
            while (element != null && !(element is DataGridRow) && !(element is System.Windows.Controls.Primitives.ToggleButton) &&
                   !(element is System.Windows.Controls.Primitives.DataGridColumnHeader))
                element = VisualTreeHelper.GetParent(element);
            if (element is DataGridRow row && row.Item is TreeRow node)
            {
                AddTreeNodes(new[] { node });
                e.Handled = true;
            }
        }

        private void OnTreeKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter || e.Key == Key.Insert)
            {
                AddTreeNodes(SelectedTreeRows);
                e.Handled = true;
            }
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            // Ctrl+Shift+A — добавить все листовые детали изделия.
            if (e.Key == Key.A && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                OnAddAll(sender, e);
                e.Handled = true;
            }
            // Ctrl+F — к поиску в списке, как в проводнике.
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
        }

        /// <summary>Esc в поиске — очистить фильтр и вернуться к списку.</summary>
        private void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape)
                return;
            SearchBox.Clear();
            PartsGrid.Focus();
            e.Handled = true;
        }

        private void OnRowPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            // Развертка или материал изменились — замечания проверки устарели.
            if (e.PropertyName == nameof(PartRow.Flat) || e.PropertyName == nameof(PartRow.LibraryMaterial))
                ScheduleChecks();
            if (e.PropertyName != nameof(PartRow.IsChecked))
                return;
            var row = (PartRow)sender;
            if (row.IsChecked)
                _checked.Add(row.Part.FullFileName);
            else
                _checked.Remove(row.Part.FullFileName);
            UpdateCounter();
        }

        private bool FilterRow(object item)
        {
            var row = (PartRow)item;
            return PartSearch.Matches(SearchBox.Text, new[] { row.FileName, row.PartNumber, row.Description, row.Material }
                .Concat(row.Part.CustomProperties.Values));
        }

        private IEnumerable<PartRow> VisibleRows => _rowsView.Cast<PartRow>();

        private void OnSearchChanged(object sender, TextChangedEventArgs e)
        {
            _rowsView?.Refresh();
            UpdateCounter();
        }

        private void UpdateCounter()
        {
            CounterText.Text = PartListText.Counter(_rows.Count, _rows.Count(r => r.IsChecked), VisibleRows.Count());
        }

        private void SetChecked(IEnumerable<PartRow> rows, bool value)
        {
            foreach (var row in rows.ToList())
                row.IsChecked = value;
        }

        private List<PartRow> SelectedRows => PartsGrid.SelectedItems.Cast<PartRow>().ToList();

        private void OnCheckAll(object sender, RoutedEventArgs e) => SetChecked(VisibleRows, true);

        private void OnCheckNone(object sender, RoutedEventArgs e) => SetChecked(VisibleRows, false);

        private void OnCheckSelected(object sender, RoutedEventArgs e)
        {
            var selected = new HashSet<PartRow>(SelectedRows);
            foreach (var row in VisibleRows)
                row.IsChecked = selected.Contains(row);
        }

        private void OnCheckSelectedRows(object sender, RoutedEventArgs e) => SetChecked(SelectedRows, true);

        private void OnUncheckSelectedRows(object sender, RoutedEventArgs e) => SetChecked(SelectedRows, false);

        private void OnPartsKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Delete)
            {
                RemoveFromList(SelectedRows);
                e.Handled = true;
                return;
            }

            // Пробел переключает отметку выделенных строк, как в проводнике.
            if (e.Key != Key.Space)
                return;
            var selected = SelectedRows;
            if (selected.Count == 0)
                return;
            SetChecked(selected, !selected.All(r => r.IsChecked));
            e.Handled = true;
        }

        private void OnRevealPart(object sender, RoutedEventArgs e)
        {
            if (PartsGrid.SelectedItem is PartRow row)
                Reveal(row.Part.FullFileName);
        }

        private void OnRevealDxf(object sender, RoutedEventArgs e)
        {
            if (PartsGrid.SelectedItem is PartRow row && _results.TryGetValue(row.Part.FullFileName, out var result) && File.Exists(result.FilePath))
                Reveal(result.FilePath);
            else
                SetStatus("Эта деталь ещё не выгружалась");
        }

        private static void Reveal(string path) => Process.Start("explorer.exe", $"/select,\"{path}\"");
    }
}
