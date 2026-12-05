using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using InvAuto.Core.Export;
using InvAuto.Core.Materials;
using InvAuto.Core.Preview;
using InvAuto.Core.Preflight;
using InvAuto.Features.Preflight;

namespace InvAuto.Features.SheetMetal
{
    // Проверка перед выгрузкой и пропущенные замечания.
    public partial class SheetMetalWindow
    {
        private PreflightSettings LoadPreflightSettings()
        {
            var settings = _context.Settings.Load<PreflightSettings>(PreflightSettings.Key);
            settings.Normalize();
            return settings;
        }

        /// <summary>Пересчёт замечаний — один раз, когда закончится текущая серия изменений.</summary>
        private void ScheduleChecks()
        {
            if (_checksScheduled)
                return;
            _checksScheduled = true;
            Dispatcher.BeginInvoke(new Action(RunChecks), DispatcherPriority.Background);
        }

        private void RunChecks()
        {
            _checksScheduled = false;
            var results = WithDismissals(PreflightChecker.CheckAll(_rows.Select(ToPreflight), _preflightSettings), _rows.Select(r => r.Part));
            foreach (var row in _rows)
                if (results.TryGetValue(row.FilePath, out var issues))
                    row.ApplyIssues(issues);
            if (PartsGrid.SelectedItem is PartRow selected)
                ShowDetails(selected);
        }

        /// <summary>
        /// Отпечаток детали для пропусков: дата сохранения файла и признак несохранённых изменений.
        /// Деталь сохранили или начали править — отпечаток другой, пропуски сбрасываются.
        /// </summary>
        private string Stamp(SheetMetalPart part)
        {
            // Несохранённые изменения — из открытого документа (на момент проверки), а не со времени сканирования.
            bool dirty = part.IsModified;
            try
            {
                if (_structure != null && _structure.SheetMetalDocuments.TryGetValue(part.FullFileName, out var document))
                    dirty = ((Inventor.Document)document).Dirty;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
            }

            long ticks = 0;
            try
            {
                if (File.Exists(part.FullFileName))
                    ticks = File.GetLastWriteTimeUtc(part.FullFileName).Ticks;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            return PreflightDismissals.Stamp(ticks, dirty);
        }

        /// <summary>Отмечает пропущенные замечания; пропуски изменившихся деталей сбрасываются (и сохраняются).</summary>
        private Dictionary<string, IReadOnlyList<PreflightIssue>> WithDismissals(
            IReadOnlyDictionary<string, IReadOnlyList<PreflightIssue>> results, IEnumerable<SheetMetalPart> parts)
        {
            var stamps = parts.GroupBy(p => p.FullFileName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => Stamp(g.First()), StringComparer.OrdinalIgnoreCase);
            bool changed = false;
            var marked = new Dictionary<string, IReadOnlyList<PreflightIssue>>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in results)
            {
                if (!stamps.TryGetValue(pair.Key, out string stamp))
                {
                    marked[pair.Key] = pair.Value;
                    continue;
                }
                changed |= _dismissals.Refresh(pair.Key, stamp);
                marked[pair.Key] = _dismissals.Apply(pair.Key, stamp, pair.Value);
            }
            if (changed)
                SaveDismissals();
            return marked;
        }

        private void SaveDismissals() => _context.Settings.Save(PreflightDismissals.Key, _dismissals);

        /// <summary>Пропустить (dismiss) или вернуть замечание детали — сразу пересчитать проверку.</summary>
        private void SetDismissed(string partPath, PreflightIssue issue, bool dismiss)
        {
            if (issue == null || !issue.CanDismiss)
                return;
            var part = _rows.FirstOrDefault(r => string.Equals(r.FilePath, partPath, StringComparison.OrdinalIgnoreCase))?.Part
                       ?? (_productParts.TryGetValue(partPath, out var p) ? p : null);
            if (part == null)
                return;
            if (dismiss)
                _dismissals.Dismiss(partPath, Stamp(part), issue.Code);
            else
                _dismissals.Restore(partPath, issue.Code);
            SaveDismissals();
            RunChecks();
            SetStatus(dismiss
                ? $"Замечание пропущено для «{Path.GetFileNameWithoutExtension(partPath)}»: {issue.Message}. Вернётся при изменении детали."
                : $"Замечание снова учитывается: {issue.Message}");
        }

        private void SetDismissed(PartRow row, PreflightIssue issue, bool dismiss) => SetDismissed(row.FilePath, issue, dismiss);

        private PreflightPart ToPreflight(PartRow row) => new PreflightPart
        {
            Key = row.FilePath,
            FileName = row.FileName,
            PartNumber = row.PartNumber,
            Thickness = row.Thickness,
            HasFlatPattern = row.HasFlatPattern,
            WillCreateFlat = _exportSettings.CreateMissingFlatPatterns,
            IsModified = row.Part.IsModified,
            NeedsUpdate = row.Part.NeedsUpdate,
            Material = row.LibraryMaterial.Check,
            MaterialThickness = row.LibraryMaterial.Material?.Thickness ?? 0,
            Drawing = row.FlatPreviewState == FlatPreviewState.Ready ? row.Flat : null,
            FlatError = row.FlatPreviewState == FlatPreviewState.Failed ? row.FlatPreviewError : string.Empty,
            BendLines = row.BendLines.Select(b => b.Line).ToList(),
            FlatLength = row.FlatLength,
            FlatWidth = row.FlatWidth,
            Marking = row.FlatPreviewState == FlatPreviewState.Ready ? row.Marking : null
        };

        /// <summary>Деталь не из списка (выгрузка всего изделия): проверяется без геометрии развертки.</summary>
        private PreflightPart ToPreflight(SheetMetalPart part)
        {
            var row = _rows.FirstOrDefault(r => string.Equals(r.FilePath, part.FullFileName, StringComparison.OrdinalIgnoreCase));
            if (row != null)
                return ToPreflight(row);
            var material = ResolvedMaterial.Resolve(_library, _assignments, part.FullFileName, part.ThicknessMm);
            return new PreflightPart
            {
                Key = part.FullFileName,
                FileName = part.Name,
                PartNumber = part.PartNumber,
                Thickness = part.ThicknessMm,
                HasFlatPattern = part.HasFlatPattern,
                WillCreateFlat = _exportSettings.CreateMissingFlatPatterns,
                IsModified = part.IsModified,
                NeedsUpdate = part.NeedsUpdate,
                Material = material.Check,
                MaterialThickness = material.Material?.Thickness ?? 0,
                FlatLength = part.FlatLengthMm,
                FlatWidth = part.FlatWidthMm
            };
        }

        /// <summary>
        /// Перед выгрузкой: если есть ошибки или предупреждения — показать их и спросить. true — выгружать.
        /// Сведения (например, «развертка не сформирована») выгрузку не останавливают.
        /// </summary>
        private bool ConfirmExport(IReadOnlyList<SheetMetalPart> parts)
        {
            if (_busy || !_preflightSettings.CheckBeforeExport)
                return !_busy;

            var results = WithDismissals(PreflightChecker.CheckAll(parts.Select(ToPreflight), _preflightSettings), parts);
            var (errors, warnings) = PreflightChecker.Summary(results);
            if (errors + warnings == 0)
                return true;

            var dialog = new PreflightWindow(results, Titles(parts), parts.Count, SetDismissed) { Owner = this };
            dialog.ShowDialog();
            if (dialog.ExportConfirmed)
            {
                _context.Log.Info($"Выгрузка с замечаниями: ошибок {errors}, предупреждений {warnings}");
                return true;
            }
            GoTo(dialog.SelectedKey, dialog.OpenViewer);
            SetStatus("Выгрузка отменена");
            return false;
        }

        private static Dictionary<string, string> Titles(IEnumerable<SheetMetalPart> parts) =>
            parts.GroupBy(p => p.FullFileName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().PartNumber.Length > 0 ? g.First().PartNumber : g.First().Name, StringComparer.OrdinalIgnoreCase);

        /// <summary>«Проверить»: формирует недостающие развертки (без них геометрия не проверяется) и показывает итог.</summary>
        private async void OnPreflight(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            if (_rows.Count == 0)
            {
                SetStatus("Список пуст — добавьте детали, чтобы проверить их");
                return;
            }

            var missing = _rows.Where(r => r.HasFlatPattern && r.FlatPreviewState != FlatPreviewState.Ready && r.FlatPreviewState != FlatPreviewState.Failed).ToList();
            if (missing.Count > 0)
                await GenerateFlatsAsync(missing, force: false);

            RunChecks();
            var results = _rows.ToDictionary(r => r.FilePath, r => r.Issues ?? (IReadOnlyList<PreflightIssue>)Array.Empty<PreflightIssue>(), StringComparer.OrdinalIgnoreCase);
            var (errors, warnings) = PreflightChecker.Summary(results);
            SetStatus($"Проверка: {results.Count} дет. · ошибки: {errors} · предупреждения: {warnings}");

            var dialog = new PreflightWindow(results, Titles(_rows.Select(r => r.Part)), null, SetDismissed) { Owner = this };
            dialog.ShowDialog();
            GoTo(dialog.SelectedKey, dialog.OpenViewer);
        }

        /// <summary>Выделить деталь в списке (сняв фильтр поиска, если он её скрывает) и при необходимости открыть развертку.</summary>
        private void GoTo(string key, bool openViewer)
        {
            if (key == null)
                return;
            var row = _rows.FirstOrDefault(r => string.Equals(r.FilePath, key, StringComparison.OrdinalIgnoreCase));
            if (row == null)
            {
                SetStatus("Этой детали нет в списке — добавьте её из дерева");
                return;
            }
            if (!VisibleRows.Contains(row))
                SearchBox.Clear();
            PartsGrid.SelectedItem = row;
            PartsGrid.ScrollIntoView(row);
            PartsGrid.Focus();
            if (openViewer)
                OpenViewer(row);
        }
    }
}
