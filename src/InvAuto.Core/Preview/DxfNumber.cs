using System.Globalization;

namespace InvAuto.Core.Preview
{
    /// <summary>
    /// Числа в DXF: всегда с точкой; пробелы по краям допускаются (NumberStyles.Float). Нечисло, NaN и
    /// бесконечность — 0: в DXF их не бывает, а в геометрии они ломают расчёты (индексы сетки, габариты).
    /// </summary>
    internal static class DxfNumber
    {
        public static double Parse(string value) => TryParse(value, out double v) ? v : 0;

        /// <summary>Конечное число; false — нечисло, NaN или бесконечность.</summary>
        public static bool TryParse(string value, out double result) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result) &&
            !double.IsNaN(result) && !double.IsInfinity(result);
    }
}
