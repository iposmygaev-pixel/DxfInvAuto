using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using InvAuto.Core.Preview;
using InvAuto.Core.SheetMetal;
using InvAuto.InventorApi;

namespace InvAuto.Features.SheetMetal
{
    // Развертки: подгрузка из кэша, формирование, окно просмотра.
    public partial class SheetMetalWindow
    {
        /// <summary>
        /// Сервис разверток для просмотра. Создаётся по текущим настройкам выгрузки,
        /// чтобы развертка в окне совпадала с будущим DXF. null — если способ выгрузки не настроен.
        /// </summary>
        private FlatPreviewService FlatService
        {
            get
            {
                if (_flatService != null)
                    return _flatService;
                try
                {
                    var writer = FlatPatternWriters.Create(_context.App, _exportSettings);
                    _flatService = new FlatPreviewService(writer, new FlatPreviewCache(FlatPreviewService.DefaultCacheFolder));
                }
                catch (Exception ex)
                {
                    _context.Log.Error("Развертки недоступны", ex);
                    SetStatus("Развертки недоступны: " + ex.Message);
                }
                return _flatService;
            }
        }

        private void CleanupFlatCache()
        {
            try
            {
                int removed = new FlatPreviewCache(FlatPreviewService.DefaultCacheFolder).Cleanup(TimeSpan.FromDays(_appSettings.CacheMaxAgeDays));
                if (removed > 0)
                    _context.Log.Info($"Удалено старых разверток из кэша: {removed}");
            }
            catch (Exception ex)
            {
                _context.Log.Warn("Не удалось очистить кэш разверток: " + ex.Message);
            }
        }

        /// <summary>
        /// Фоном подгружает миниатюры и уже сформированные развертки из кэша.
        /// Новые DXF здесь не создаются — только по кнопке «Сформировать развертки».
        /// </summary>
        private async void StartPreviewLoading()
        {
            int generation = ++_previewGeneration;
            var pending = _rows.Where(r => !r.ThumbnailLoaded || !r.FlatCacheChecked).ToList();
            foreach (var row in pending)
            {
                await Dispatcher.Yield(DispatcherPriority.Background);
                if (generation != _previewGeneration)
                    return;
                LoadCachedPreview(row);
            }
        }

        private void LoadCachedPreview(PartRow row)
        {
            string key = row.Part.FullFileName;
            var document = _structure.SheetMetalDocuments[key];

            if (!row.ThumbnailLoaded)
            {
                if (!_thumbnails.TryGetValue(key, out var thumbnail))
                {
                    thumbnail = PreviewService.Thumbnail((Inventor.Document)document);
                    _thumbnails[key] = thumbnail;
                }
                row.Thumbnail = thumbnail;
                row.ThumbnailLoaded = true;
            }

            if (row.FlatCacheChecked)
                return;

            if (_flatPreviews.TryGetValue(key, out var preview))
            {
                row.ApplyPreview(preview);
            }
            else if (!row.HasFlatPattern)
            {
                row.ApplyPreview(FlatPreview.NoFlatPattern);
            }
            else if (FlatService is FlatPreviewService service)
            {
                preview = service.FromCache(document);
                if (preview.State == FlatPreviewState.Ready)
                    _flatPreviews[key] = preview;
                row.ApplyPreview(preview);
            }
            else
            {
                row.FlatCacheChecked = true;
            }
        }

        private async void OnGenerateFlats(object sender, RoutedEventArgs e)
        {
            var rows = _rows.Where(r => r.IsChecked).ToList();
            if (rows.Count == 0)
            {
                SetStatus("Нет отмеченных деталей — отметьте нужные галочкой или кнопками группы «Отметка»");
                return;
            }
            await GenerateFlatsAsync(rows, force: false);
        }

        private async void OnRegenerateSelected(object sender, RoutedEventArgs e)
        {
            var rows = SelectedRows;
            if (rows.Count == 0)
            {
                SetStatus("Выделите детали в списке, чтобы сформировать их развертки заново");
                return;
            }
            await GenerateFlatsAsync(rows, force: true);
        }

        /// <summary>Формирует развертки (DXF в кэш) тем же способом, что и выгрузка, и показывает их.</summary>
        private async Task GenerateFlatsAsync(List<PartRow> rows, bool force)
        {
            if (_busy)
                return;

            var service = FlatService;
            if (service == null)
            {
                ShowError("Не удалось подготовить формирование разверток. Проверьте способ выгрузки в «Параметрах выгрузки».");
                return;
            }

            var todo = rows.Where(r => r.HasFlatPattern && (force || r.FlatPreviewState != FlatPreviewState.Ready)).ToList();
            foreach (var row in rows.Where(r => !r.HasFlatPattern))
                row.ApplyPreview(FlatPreview.NoFlatPattern);
            if (todo.Count == 0)
            {
                SetStatus(rows.Count == 1 ? $"Развертка «{rows[0].FileName}» уже сформирована" : "Развертки этих деталей уже сформированы");
                return;
            }

            _previewGeneration++; // фоновая подгрузка не должна вклиниваться
            SetBusy(true, todo.Count);
            int ok = 0, failed = 0;
            bool screenUpdating = _context.App.ScreenUpdating;
            try
            {
                _context.App.ScreenUpdating = false;
                for (int i = 0; i < todo.Count && !_cancelRequested; i++)
                {
                    var row = todo[i];
                    SetStatus($"Формирование разверток {i + 1} из {todo.Count}: {row.FileName}");
                    await Dispatcher.Yield(DispatcherPriority.Background);

                    string key = row.Part.FullFileName;
                    FlatPreview preview;
                    try
                    {
                        preview = service.Generate(_structure.SheetMetalDocuments[key]);
                    }
                    catch (Exception ex)
                    {
                        _context.Log.Error($"Развертка {row.FileName}", ex);
                        preview = FlatPreview.Failed(ex.Message);
                    }

                    if (preview.State == FlatPreviewState.Ready)
                    {
                        _flatPreviews[key] = preview;
                        ok++;
                    }
                    else
                    {
                        _flatPreviews.Remove(key);
                        if (preview.State == FlatPreviewState.Failed)
                            failed++;
                    }
                    row.ApplyPreview(preview);
                    Progress.Value++;
                }
            }
            finally
            {
                _context.App.ScreenUpdating = screenUpdating;
                SetBusy(false, 0);
            }

            SetStatus(PartListText.FlatsGenerated(ok, failed, _cancelRequested));
            if (PartsGrid.SelectedItem is PartRow selected)
                ShowDetails(selected);
            StartPreviewLoading();
        }

        /// <summary>Настройки выгрузки изменились — развертки в окне больше не соответствуют будущему DXF.</summary>
        private void ResetFlatPreviews()
        {
            _flatService = null;
            _flatPreviews.Clear();
            foreach (var row in _rows)
                row.FlatCacheChecked = false;
            StartPreviewLoading();
        }

        private void OnCancel(object sender, RoutedEventArgs e)
        {
            _cancelRequested = true;
            SetStatus("Останавливаю…");
        }

        private void OnOpenViewer(object sender, RoutedEventArgs e) => OpenViewer(PartsGrid.SelectedItem as PartRow);

        private void OnPartsDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // Только по строке: двойной щелчок по заголовку колонки — это подгонка ширины, а не просмотр.
            var element = e.OriginalSource as DependencyObject;
            while (element != null && !(element is DataGridRow) && !(element is System.Windows.Controls.Primitives.DataGridColumnHeader))
                element = System.Windows.Media.VisualTreeHelper.GetParent(element);
            if (element is DataGridRow row && row.Item is PartRow part)
            {
                OpenViewer(part);
                e.Handled = true;
            }
        }

        private void OnDetailsFlatClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2 && Details.DataContext is PartRow row)
                OpenViewer(row);
        }

        /// <summary>Окно просмотра: листает детали текущего списка (с учётом поиска), начиная с выбранной.</summary>
        private void OpenViewer(PartRow start)
        {
            if (_busy)
                return;
            var rows = VisibleRows.ToList();
            if (rows.Count == 0)
            {
                SetStatus("В списке нет деталей для просмотра");
                return;
            }
            int index = start == null ? 0 : Math.Max(0, rows.IndexOf(start));

            var viewer = new FlatViewerWindow(rows, index, async row =>
            {
                // Быстро листают, пока формируется предыдущая развертка, — дожидаемся её.
                while (_busy)
                    await Task.Delay(100);
                if (row.FlatPreviewState == FlatPreviewState.Ready)
                    return true;
                await GenerateFlatsAsync(new List<PartRow> { row }, force: false);
                return row.FlatPreviewState == FlatPreviewState.Ready;
            }, _collapsedDetails, (r, key) => _bendSettings.HasLineOverride(r.Part.FullFileName, key), SetMarkingPosition, SetDismissed, SetRotation) { Owner = this };
            viewer.ShowDialog();
        }
    }
}
