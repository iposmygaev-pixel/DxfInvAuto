using System.Globalization;
using System.Linq;
using System.Windows;
using InvAuto.Core.Bends;
using InvAuto.Core.Export;
using InvAuto.Core.Flat;
using InvAuto.Core.Marking;
using InvAuto.Core.Materials;
using InvAuto.Core.Settings;
using InvAuto.Core.SheetMetal;
using InvAuto.Core.Preflight;
using InvAuto.Features.Service;

namespace InvAuto.Features.SheetMetal
{
    // Параметры выгрузки и настройки приложения: что перечитать после изменения или сброса.
    public partial class SheetMetalWindow
    {
        private AppSettings LoadAppSettings()
        {
            var settings = _context.Settings.Load<AppSettings>(AppSettings.Key);
            settings.Normalize();
            return settings;
        }

        private void OnSettings(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            var sample = (PartsGrid.SelectedItem as PartRow)?.Part ?? _rows.FirstOrDefault()?.Part;
            var dialog = new ExportSettingsWindow(_exportSettings, DefaultOutputFolder, sample, AssemblyName) { Owner = this };
            if (dialog.ShowDialog() != true)
                return;

            _context.Settings.Save(ExportSettingsKey, _exportSettings);
            foreach (var row in _rows)
                ApplyBends(row);
            ResetFlatPreviews();
            ScheduleChecks(); // «Создавать развертку, если её нет» меняет важность замечания
        }

        private void OnAppSettings(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            var dialog = new AppSettingsWindow(_context) { Owner = this };
            dialog.ShowDialog();
            _appSettings = LoadAppSettings();
            _preflightSettings = LoadPreflightSettings();
            _dismissals = _context.Settings.Load<PreflightDismissals>(PreflightDismissals.Key); // могли сбросить
            ScheduleChecks();

            var reset = dialog.ResetKeys;
            if (reset.Contains(MaterialAssignments.Key))
            {
                _assignments = _context.Settings.Load<MaterialAssignments>(MaterialAssignments.Key);
                ApplyMaterials();
            }
            if (reset.Contains(ExportSettingsKey))
            {
                _exportSettings = _context.Settings.Load<FlatPatternExportSettings>(ExportSettingsKey);
                ProductQuantityBox.Text = ProductQuantity.ToString(CultureInfo.InvariantCulture);
                foreach (var row in _rows)
                    row.Total = row.Quantity * ProductQuantity; // «Всего» — по новому числу изделий
            }
            if (reset.Contains(BendSettingsKey))
                _bendSettings = _context.Settings.Load<BendSettings>(BendSettingsKey);
            if (reset.Contains(FlatRotationSettings.Key))
            {
                _rotationSettings = _context.Settings.Load<FlatRotationSettings>(FlatRotationSettings.Key);
                foreach (var row in _rows)
                    row.ApplyRotation(_rotationSettings.For(row.FilePath));
            }
            if (reset.Contains(MarkingSettings.Key))
            {
                _markingSettings = _context.Settings.Load<MarkingSettings>(MarkingSettings.Key);
                foreach (var row in _rows)
                    ApplyMarking(row);
            }
            if (reset.Contains(ViewSettingsKey))
            {
                _viewSettings = _context.Settings.Load<SheetMetalViewSettings>(ViewSettingsKey);
                _viewSettings.Normalize();
                WindowState = WindowState.Normal;
                ApplyViewSettings();
                BuildPartColumns();
            }
            if (reset.Contains(ExportSettingsKey) || reset.Contains(BendSettingsKey))
            {
                foreach (var row in _rows)
                    ApplyBends(row);
            }

            // Развертки зависят от параметров выгрузки и лежат в кэше: после сброса или очистки перечитываем.
            if (dialog.CacheCleared || reset.Contains(ExportSettingsKey))
                ResetFlatPreviews();
            else if (reset.Contains(BendSettingsKey) && PartsGrid.SelectedItem is PartRow selected)
                ShowDetails(selected);

            if (dialog.CacheCleared)
                SetStatus("Кэш разверток очищен — сформируйте развертки заново");
            else if (reset.Count > 0)
                SetStatus("Настройки сброшены к значениям по умолчанию");
        }
    }
}
