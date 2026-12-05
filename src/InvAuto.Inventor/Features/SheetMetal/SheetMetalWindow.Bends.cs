using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using InvAuto.Core.Preview;

namespace InvAuto.Features.SheetMetal
{
    // Линии гиба: общие, для детали и для отдельных линий.
    public partial class SheetMetalWindow
    {
        /// <summary>Слои линий гиба: стандартные слои Inventor и переименованные в параметрах выгрузки.</summary>
        private IReadOnlyCollection<string> BendLayers => _exportSettings.EffectiveBendLayers();

        private void ApplyBends(PartRow row)
        {
            string key = row.Part.FullFileName;
            row.ApplyBends(_bendSettings.Resolver(key), _bendSettings.For(key), _bendSettings.HasOverride(key),
                _bendSettings.LineOverrideCount(key), BendLayers);
        }

        private void SaveBendSettings()
        {
            _context.Settings.Save(BendSettingsKey, _bendSettings);
            foreach (var row in _rows)
                ApplyBends(row);
            if (PartsGrid.SelectedItem is PartRow selected)
                ShowDetails(selected);
        }

        /// <summary>Пример для расчёта в диалоге: первая выбранная деталь со сформированной разверткой.</summary>
        private (string Name, IReadOnlyList<double> Lines) BendSample(IEnumerable<PartRow> rows)
        {
            var list = rows.ToList();
            var withLines = list.FirstOrDefault(r => r.BendLines.Count > 0);
            if (withLines != null)
                return (withLines.FileName, withLines.BendLines.Select(l => l.Line.Length).ToList());
            return (list.FirstOrDefault()?.FileName, Array.Empty<double>());
        }

        private void OnBendDefaults(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            var (name, lines) = BendSample(SelectedRows.Count > 0 ? SelectedRows : _rows.ToList());
            var dialog = new BendSettingsWindow(_bendSettings.Default, _bendSettings.Default, personal: false, usesDefaults: false,
                "Общие настройки — для всех деталей без персональных настроек.", name, lines) { Owner = this };
            if (dialog.ShowDialog() != true)
                return;

            _bendSettings.Default = dialog.Result;
            SaveBendSettings();
            SetStatus("Линии гиба по умолчанию: " + _bendSettings.Default.FullSummary);
        }

        private void OnBendSelected(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            var rows = SelectedRows;
            if (rows.Count == 0)
            {
                SetStatus("Выделите детали в списке (Ctrl/Shift + щелчок), чтобы задать им свои линии гиба");
                return;
            }

            var first = rows[0];
            bool usesDefaults = rows.All(r => !r.BendsPersonal);
            var (name, lines) = BendSample(rows);
            string scope = rows.Count == 1 ? $"Деталь «{first.FileName}»." : $"Выделено деталей: {rows.Count}.";
            int ownLines = rows.Sum(r => r.PersonalLineCount);
            if (ownLines > 0)
                scope += $" Линий со своими параметрами: {ownLines} — они остаются как есть (кнопка «По линиям»).";
            var dialog = new BendSettingsWindow(first.Bends, _bendSettings.Default, personal: true, usesDefaults,
                scope, name, lines) { Owner = this };
            if (dialog.ShowDialog() != true)
                return;

            foreach (var row in rows)
            {
                if (dialog.Result == null)
                    _bendSettings.ClearOverride(row.Part.FullFileName);
                else
                    _bendSettings.SetOverride(row.Part.FullFileName, dialog.Result);
            }
            SaveBendSettings();
            SetStatus(dialog.Result == null
                ? $"Деталей на общих настройках линий гиба: {rows.Count}"
                : $"Свои линии гиба ({dialog.Result.FullSummary}) для деталей: {rows.Count}");
        }

        /// <summary>Индивидуальная настройка линий гиба выделенной детали.</summary>
        private async void OnBendLines(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            if (!(PartsGrid.SelectedItem is PartRow row))
            {
                SetStatus("Выделите деталь в списке, чтобы настроить её линии гиба по отдельности");
                return;
            }
            if (!row.HasFlatPattern)
            {
                SetStatus($"У детали «{row.FileName}» нет развертки");
                return;
            }

            // Линии берутся из сформированной развертки — если её ещё нет, формируем.
            if (row.FlatPreviewState != FlatPreviewState.Ready)
            {
                await GenerateFlatsAsync(new List<PartRow> { row }, force: false);
                if (row.FlatPreviewState != FlatPreviewState.Ready)
                {
                    ShowError($"Не удалось сформировать развертку «{row.FileName}»: {row.FlatPreviewError}");
                    return;
                }
            }

            string key = row.Part.FullFileName;
            string partSummary = (_bendSettings.HasOverride(key) ? "своя — " : "общие — ") + _bendSettings.For(key).FullSummary;
            var dialog = new BendLinesWindow(row.FileName, row.Preview, _bendSettings.For(key), partSummary,
                _bendSettings.LineOverrides(key), BendLayers, row.Rotation) { Owner = this };
            if (dialog.ShowDialog() != true)
                return;

            _bendSettings.SetLineOverrides(key, dialog.Result);
            SaveBendSettings();
            SetStatus(dialog.Result.Count == 0
                ? $"Все линии гиба «{row.FileName}» — как у детали"
                : $"Своих линий гиба у «{row.FileName}»: {dialog.Result.Count}");
        }

        private void OnBendReset(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            var rows = SelectedRows.Where(r => r.BendsPersonal || r.PersonalLineCount > 0).ToList();
            if (rows.Count == 0)
            {
                SetStatus("У выделенных деталей нет своих настроек линий гиба");
                return;
            }
            foreach (var row in rows)
            {
                _bendSettings.ClearOverride(row.Part.FullFileName);
                _bendSettings.ClearLineOverrides(row.Part.FullFileName);
            }
            SaveBendSettings();
            SetStatus($"Возвращены общие настройки линий гиба для деталей: {rows.Count}");
        }
    }
}
