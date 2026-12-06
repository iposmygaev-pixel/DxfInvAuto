using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using InvAuto.Core.Export;
using InvAuto.InventorApi;

namespace InvAuto.Features.SheetMetal
{
    // Выгрузка DXF, CSV-отчёт, число изделий.
    public partial class SheetMetalWindow
    {
        private async void OnExportChecked(object sender, RoutedEventArgs e)
        {
            var parts = _rows.Where(r => r.IsChecked).Select(r => r.Part).ToList();
            if (parts.Count == 0)
            {
                SetStatus("Нет отмеченных деталей — отметьте нужные галочкой или кнопками группы «Отметка»");
                return;
            }
            if (ConfirmExport(parts))
                await ExportAsync(parts);
        }

        private async void OnExportAll(object sender, RoutedEventArgs e)
        {
            var parts = _structure.Root.CollectSheetMetal();
            if (ConfirmExport(parts))
                await ExportAsync(parts);
        }

        private async Task ExportAsync(IReadOnlyList<SheetMetalPart> parts)
        {
            if (_busy || parts.Count == 0)
                return;

            IFlatPatternWriter writer;
            try
            {
                writer = FlatPatternWriters.Create(_context.App, _exportSettings);
            }
            catch (Exception ex)
            {
                ShowError(ex.Message + "\n\nПроверьте способ выгрузки в «Параметрах выгрузки».");
                return;
            }

            string folder = OutputFolder;
            var exporter = new FlatPatternExporter(_exportSettings, folder, AssemblyName, writer)
            {
                BendOptions = part => _bendSettings.Resolver(part.FullFileName),
                Marking = part => _markingSettings.For(part.FullFileName),
                MarkingPosition = part => _markingSettings.PositionFor(part.FullFileName),
                Rotation = part => _rotationSettings.For(part.FullFileName),
                BendLayers = BendLayers,
                RawDxfWritten = (collected, raw) => RememberRawFlat(collected.Info.FullFileName, raw)
            };
            var results = new List<ExportResult>(parts.Count);
            bool flatsCreated = false;

            _previewGeneration++; // останавливаем загрузку превью на время выгрузки
            SetBusy(true, parts.Count);
            bool screenUpdating = _context.App.ScreenUpdating;
            try
            {
                _context.App.ScreenUpdating = false;
                foreach (var part in parts)
                {
                    if (_cancelRequested)
                        break;
                    SetStatus($"Выгрузка {results.Count + 1} из {parts.Count}: {part.Name}");
                    await Dispatcher.Yield(DispatcherPriority.Background);

                    var result = exporter.Export(_structure.ToCollected(part));
                    results.Add(result);
                    _results[part.FullFileName] = result;
                    Log(result);

                    if (result.Part.HasFlatPattern && _originals.TryGetValue(part.FullFileName, out var original) && !original.HasFlatPattern)
                    {
                        original.HasFlatPattern = true;
                        // «Выгрузить всё» работает с копиями деталей, а строки списка построены по _productParts.
                        if (_productParts.TryGetValue(part.FullFileName, out var listed))
                            listed.HasFlatPattern = true;
                        _flatPreviews.Remove(part.FullFileName);
                        flatsCreated = true;
                    }

                    var row = _rows.FirstOrDefault(r => string.Equals(r.Part.FullFileName, part.FullFileName, StringComparison.OrdinalIgnoreCase));
                    row?.ApplyResult(result);
                    Progress.Value++;
                }
            }
            finally
            {
                _context.App.ScreenUpdating = screenUpdating;
                SetBusy(false, 0);
            }

            _lastOutputFolder = folder;
            string report = WriteReport(results, folder);
            Summarize(results, folder, report);

            if (flatsCreated)
                RebuildRows();
            else
                StartPreviewLoading();

            if (_exportSettings.OpenFolderAfterExport && Directory.Exists(folder))
                Process.Start("explorer.exe", $"\"{folder}\"");
        }

        /// <summary>
        /// DXF, записанный транслятором при выгрузке, — это и есть развертка (до обработки линий гиба):
        /// кладём его в кэш, чтобы она сразу была видна в окне.
        /// </summary>
        private void RememberRawFlat(string key, string rawPath)
        {
            try
            {
                var preview = FlatService?.StoreRaw(_structure.SheetMetalDocuments[key], rawPath);
                if (preview == null)
                    return;
                _flatPreviews[key] = preview;
                RowFor(key)?.ApplyPreview(preview);
            }
            catch (Exception ex)
            {
                _context.Log.Warn($"Развертка {key} не сохранена в кэш: {ex.Message}");
            }
        }

        private PartRow RowFor(string key) =>
            _rows.FirstOrDefault(r => string.Equals(r.Part.FullFileName, key, StringComparison.OrdinalIgnoreCase));

        private string WriteReport(List<ExportResult> results, string folder)
        {
            if (!_exportSettings.WriteCsvReport)
                return null;
            try
            {
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, ExportSummary.CsvReportName(AssemblyName, DateTime.Now));
                CsvReport.Write(path, results, _exportSettings.QuantityMultiplier);
                return path;
            }
            catch (Exception ex)
            {
                _context.Log.Error("Не удалось записать CSV-отчёт", ex);
                return null;
            }
        }

        private void Summarize(List<ExportResult> results, string folder, string report)
        {
            var summary = new ExportSummary(results);
            SetStatus(summary.StatusLine(folder, report));
            if (summary.FailureMessage() is string failures)
                ShowError(failures);
        }

        private void Log(ExportResult result)
        {
            string line = ExportSummary.LogLine(result);
            if (result.Status == ExportStatus.Failed)
                _context.Log.Error(line);
            else
                _context.Log.Info(line);
        }

        private void OnOpenFolder(object sender, RoutedEventArgs e)
        {
            string folder = _lastOutputFolder ?? OutputFolder;
            if (Directory.Exists(folder))
                Process.Start("explorer.exe", $"\"{folder}\"");
            else
                SetStatus($"Папка ещё не создана: {folder}");
        }

        private void OnProductQuantityKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                OnProductQuantityChanged(sender, e);
        }

        private void OnProductQuantityChanged(object sender, RoutedEventArgs e)
        {
            if (!Core.SheetMetal.ProductQuantity.TryParse(ProductQuantityBox.Text, CultureInfo.CurrentCulture, out int value))
            {
                ProductQuantityBox.Text = ProductQuantity.ToString(CultureInfo.InvariantCulture);
                return;
            }
            if (value == _exportSettings.QuantityMultiplier)
                return;

            _exportSettings.QuantityMultiplier = value;
            _context.Settings.Save(ExportSettingsKey, _exportSettings);
            foreach (var row in _rows)
                row.Total = row.Quantity * value;
        }
    }
}
