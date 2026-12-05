using System.Collections.Generic;
using System.Globalization;
using InvAuto.Core.Materials;
using InvAuto.Core.Preview;

namespace InvAuto.Core.Reports
{
    /// <summary>Замечания к позиции ведомости: почему нет площади, массы или реза.</summary>
    public static class ReportNotes
    {
        public static string For(bool hasFlatPattern, FlatPreviewState flatState, string flatError,
            ResolvedMaterial material, double thickness, int openChains)
        {
            var culture = CultureInfo.CurrentCulture;
            var notes = new List<string>();
            if (!hasFlatPattern)
                notes.Add("нет развертки");
            else if (flatState == FlatPreviewState.Failed)
                notes.Add("ошибка развертки: " + flatError);
            else if (flatState != FlatPreviewState.Ready)
                notes.Add("развертка не сформирована");
            if (material.Source == MaterialSource.None)
                notes.Add(string.Format(culture, "нет материала {0:0.##} мм в библиотеке", thickness));
            if (material.ThicknessMismatch)
                notes.Add(string.Format(culture, "материал {0:0.##} мм, деталь {1:0.##} мм", material.Material?.Thickness, thickness));
            if (openChains > 0)
                notes.Add($"разрыв контура: {openChains} шт.");
            return string.Join("; ", notes);
        }

        /// <summary>Строка состояния после сохранения ведомости.</summary>
        public static string Saved(IEnumerable<string> fileNames, ReportGroup totals) =>
            $"Ведомость сохранена: {string.Join(" и ", fileNames)} · позиций {totals.Positions}, деталей {totals.Quantity}" +
            (totals.Mass is double mass ? string.Format(CultureInfo.CurrentCulture, ", масса {0:0.##} кг", mass) : string.Empty) +
            (totals.Incomplete > 0 ? $" · без данных: {totals.Incomplete} поз. (см. замечания)" : string.Empty);
    }
}
