using System.Globalization;

namespace InvAuto.Core.Preview
{
    /// <summary>Числа в DXF: всегда с точкой; пробелы по краям допускаются (NumberStyles.Float), нечисло — 0.</summary>
    internal static class DxfNumber
    {
        public static double Parse(string value) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
    }
}
