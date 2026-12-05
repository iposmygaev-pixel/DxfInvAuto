using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using InvAuto.Core.Flat;
using InvAuto.Core.Marking;
using InvAuto.Core.Preview;

namespace InvAuto.Features.SheetMetal
{
    // Маркировка, место текста и поворот развертки (в том числе из окна просмотра).
    public partial class SheetMetalWindow
    {
        private void ApplyMarking(PartRow row)
        {
            string key = row.Part.FullFileName;
            row.ApplyMarking(_markingSettings.For(key), _markingSettings.HasOverride(key), _markingSettings.PositionFor(key));
        }

        private void SaveMarkingSettings()
        {
            _context.Settings.Save(MarkingSettings.Key, _markingSettings);
            foreach (var row in _rows)
                ApplyMarking(row);
            ScheduleChecks();
            if (PartsGrid.SelectedItem is PartRow selected)
                ShowDetails(selected);
        }

        /// <summary>Поворот развертки из окна просмотра (0 — без поворота): сохраняется для детали.</summary>
        private void SetRotation(PartRow row, double rotation)
        {
            _rotationSettings.Set(row.FilePath, rotation);
            _context.Settings.Save(FlatRotationSettings.Key, _rotationSettings);
            row.ApplyRotation(_rotationSettings.For(row.FilePath));
            ScheduleChecks();
            if (PartsGrid.SelectedItem == row)
                ShowDetails(row);
            SetStatus(row.Rotated
                ? $"Развертка «{row.FileName}» повёрнута на {row.Rotation.ToString("0.##", CultureInfo.CurrentCulture)}°"
                : $"Поворот развертки «{row.FileName}» сброшен");
        }

        /// <summary>Место маркировки из окна просмотра: null — снова автоматически.</summary>
        private void SetMarkingPosition(PartRow row, MarkingPosition position)
        {
            string key = row.Part.FullFileName;
            if (position == null)
                _markingSettings.ClearPosition(key);
            else
                _markingSettings.SetPosition(key, position.X, position.Y, position.EffectiveAngle, position.Height);
            _context.Settings.Save(MarkingSettings.Key, _markingSettings);
            ApplyMarking(row);
            ScheduleChecks();
            if (PartsGrid.SelectedItem == row)
                ShowDetails(row);
        }

        /// <summary>Пример для окна маркировки: первая из строк со сформированной разверткой.</summary>
        private (string Name, Func<MarkingOptions, (FlatDrawing, MarkingResult)> Render) MarkingSample(IEnumerable<PartRow> rows)
        {
            var list = rows.ToList();
            var ready = list.FirstOrDefault(r => r.FlatPreviewState == FlatPreviewState.Ready);
            if (ready != null)
                return (ready.FileName, ready.RenderWithMarking);
            return (list.FirstOrDefault()?.FileName, null);
        }

        private void OnMarkingDefaults(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            var (name, render) = MarkingSample(SelectedRows.Count > 0 ? SelectedRows : _rows.ToList());
            var dialog = new MarkingSettingsWindow(_markingSettings.Default, _markingSettings.Default, personal: false, usesDefaults: false,
                "Общие настройки — для всех деталей без своих настроек маркировки.", name, render) { Owner = this };
            if (dialog.ShowDialog() != true)
                return;

            _markingSettings.Default = dialog.Result;
            SaveMarkingSettings();
            SetStatus("Маркировка по умолчанию: " + _markingSettings.Default.Summary);
        }

        private void OnMarkingSelected(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            var rows = SelectedRows;
            if (rows.Count == 0)
            {
                SetStatus("Выделите детали в списке, чтобы задать им свою маркировку");
                return;
            }

            var first = rows[0];
            bool usesDefaults = rows.All(r => !r.MarkingPersonal);
            var (name, render) = MarkingSample(rows);
            string scope = rows.Count == 1 ? $"Деталь «{first.FileName}»." : $"Выделено деталей: {rows.Count}.";
            var dialog = new MarkingSettingsWindow(first.MarkingOptions, _markingSettings.Default, personal: true, usesDefaults,
                scope, name, render) { Owner = this };
            if (dialog.ShowDialog() != true)
                return;

            foreach (var row in rows)
            {
                if (dialog.Result == null)
                    _markingSettings.ClearOverride(row.Part.FullFileName);
                else
                    _markingSettings.SetOverride(row.Part.FullFileName, dialog.Result);
            }
            SaveMarkingSettings();
            SetStatus(dialog.Result == null
                ? $"Деталей на общих настройках маркировки: {rows.Count}"
                : $"Своя маркировка ({dialog.Result.Summary}) для деталей: {rows.Count}");
        }

        private void OnMarkingReset(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            var rows = SelectedRows.Where(r => r.MarkingPersonal || r.MarkingPosition != null).ToList();
            if (rows.Count == 0)
            {
                SetStatus("У выделенных деталей нет своей маркировки");
                return;
            }
            foreach (var row in rows)
            {
                _markingSettings.ClearOverride(row.Part.FullFileName);
                _markingSettings.ClearPosition(row.Part.FullFileName); // и место, заданное вручную
            }
            SaveMarkingSettings();
            SetStatus($"Возвращена общая маркировка для деталей: {rows.Count}");
        }
    }
}
