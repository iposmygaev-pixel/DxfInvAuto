using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using InvAuto.Core.Materials;
using InvAuto.Features.Materials;

namespace InvAuto.Features.SheetMetal
{
    // Материалы деталей из библиотеки.
    public partial class SheetMetalWindow
    {
        private void LoadMaterials()
        {
            _assignments = _context.Settings.Load<MaterialAssignments>(MaterialAssignments.Key);
            try
            {
                _library = _materialStore.Load();
                _libraryError = null;
            }
            catch (Exception ex)
            {
                // Повреждённый файл не перезаписываем: работаем без библиотеки и сообщаем пользователю.
                _context.Log.Error("Библиотека материалов недоступна", ex);
                _library = new MaterialLibrary();
                _libraryError = ex.Message;
                Dispatcher.BeginInvoke(new Action(() => ShowError(ex.Message)), DispatcherPriority.Background);
            }
        }

        private void ApplyMaterial(PartRow row) =>
            row.ApplyMaterial(ResolvedMaterial.Resolve(_library, _assignments, row.Part.FullFileName, row.Thickness));

        private void ApplyMaterials()
        {
            foreach (var row in _rows)
                ApplyMaterial(row);
            if (PartsGrid.SelectedItem is PartRow selected)
                ShowDetails(selected);
        }

        private void OnMaterialLibrary(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            if (_libraryError != null)
            {
                ShowError(_libraryError);
                return;
            }
            var dialog = new MaterialLibraryWindow(_library, _materialStore, _context.Log) { Owner = this };
            if (dialog.ShowDialog() != true || dialog.Result == null)
                return;
            _library = dialog.Result;
            ApplyMaterials();
            SetStatus($"Библиотека материалов сохранена: {_library.Materials.Count}");
        }

        private void OnAssignMaterial(object sender, RoutedEventArgs e)
        {
            var rows = SelectedRows;
            if (_busy || rows.Count == 0)
            {
                SetStatus("Выделите детали в списке, чтобы назначить им материал");
                return;
            }
            if (_libraryError != null)
            {
                ShowError(_libraryError);
                return;
            }

            var ids = rows.Select(r => _assignments.For(r.Part.FullFileName)).Distinct().ToList();
            var dialog = new MaterialPickerWindow(_library, rows.Select(r => r.Thickness).ToList(), rows.Count, ids.Count == 1 ? ids[0] : null)
            {
                Owner = this
            };
            if (dialog.ShowDialog() != true)
                return;
            SetMaterial(rows, dialog.SelectedId);
        }

        private void OnMaterialByThickness(object sender, RoutedEventArgs e)
        {
            var rows = SelectedRows;
            if (_busy || rows.Count == 0)
            {
                SetStatus("Выделите детали в списке");
                return;
            }
            SetMaterial(rows, null);
        }

        private void SetMaterial(IReadOnlyList<PartRow> rows, string materialId)
        {
            foreach (var row in rows)
                _assignments.Set(row.Part.FullFileName, materialId);
            try
            {
                _context.Settings.Save(MaterialAssignments.Key, _assignments);
            }
            catch (Exception ex)
            {
                _context.Log.Error("Не удалось сохранить материалы деталей", ex);
                ShowError("Не удалось сохранить материалы деталей: " + ex.Message);
            }
            foreach (var row in rows)
                ApplyMaterial(row);
            if (PartsGrid.SelectedItem is PartRow selected)
                ShowDetails(selected);

            var material = _library.Find(materialId);
            SetStatus(material == null
                ? $"Материал по толщине: {rows.Count} дет."
                : $"Назначен материал «{material.Name}»: {rows.Count} дет.");
        }
    }
}
