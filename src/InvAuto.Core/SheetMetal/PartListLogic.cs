using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace InvAuto.Core.SheetMetal
{
    /// <summary>Поиск в списке деталей: подстрока в любом из полей, без учёта регистра.</summary>
    public static class PartSearch
    {
        public static bool Matches(string query, IEnumerable<string> values)
        {
            string text = query?.Trim() ?? string.Empty;
            if (text.Length == 0)
                return true;
            return values != null && values.Any(v => v != null && v.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }

    /// <summary>Тексты строки состояния окна «Листовые детали», которые зависят только от чисел.</summary>
    public static class PartListText
    {
        /// <summary>Счётчик под списком: «В списке 5 · отмечено 2 · показано 3».</summary>
        public static string Counter(int total, int checkedCount, int visible) =>
            $"В списке {total} · отмечено {checkedCount}" + (visible != total ? $" · показано {visible}" : string.Empty);

        /// <summary>Итог добавления в список. known — сколько листовых деталей нашлось в источнике.</summary>
        public static string Added(string source, int known, int added, int already)
        {
            if (known == 0)
                return $"В «{source}» нет листовых деталей";
            if (added == 0)
                return $"Детали из «{source}» уже в списке ({already})";
            return $"Добавлено в список из «{source}»: {added}" + (already > 0 ? $", уже были в списке: {already}" : string.Empty);
        }

        /// <summary>Строка состояния после чтения состава.</summary>
        public static string Structure(int total, int withoutFlat, bool listEmpty) =>
            $"Листовых деталей в изделии: {total}" +
            (withoutFlat > 0 ? $", без развертки: {withoutFlat}" : string.Empty) +
            (listEmpty ? " · двойной щелчок по узлу дерева добавляет его детали в список" : string.Empty);

        /// <summary>Итог формирования разверток.</summary>
        public static string FlatsGenerated(int ok, int failed, bool cancelled) =>
            $"Сформировано разверток: {ok}" +
            (failed > 0 ? $", ошибок: {failed} (причина — в подсказке ячейки и в логе)" : string.Empty) +
            (cancelled ? " · остановлено" : string.Empty);

        /// <summary>Что показать про восстановленный список.</summary>
        public static string Restored(int present, int missing) =>
            $"Восстановлен сохранённый список: {present} дет." + (missing > 0 ? $" Больше нет в сборке: {missing}." : string.Empty);
    }

    /// <summary>Какую строку выделить после удаления — как в проводнике: стоявшую на месте первой удалённой.</summary>
    public static class ListSelection
    {
        /// <summary>
        /// Индекс в списке после удаления. before — видимые строки до удаления, removed — удаляемые,
        /// remaining — сколько видимых строк останется. -1 — выделять нечего.
        /// </summary>
        public static int AfterRemoval<T>(IReadOnlyList<T> before, IEnumerable<T> removed, int remaining)
        {
            if (before == null || removed == null || remaining <= 0)
                return -1;
            var comparer = EqualityComparer<T>.Default;
            int first = -1;
            foreach (var item in removed)
            {
                for (int i = 0; i < before.Count; i++)
                {
                    if (!comparer.Equals(before[i], item))
                        continue;
                    if (first < 0 || i < first)
                        first = i;
                    break;
                }
            }
            return first < 0 ? -1 : Math.Min(first, remaining - 1);
        }
    }

    /// <summary>Ключи сортировки, которые не сводятся к одному полю.</summary>
    public static class PartSortKeys
    {
        /// <summary>Габариты — по большей стороне, при равенстве — по меньшей; без развертки — null (в конец).</summary>
        public static double? FlatSize(double length, double width)
        {
            if (length <= 0)
                return null;
            double big = Math.Max(length, width);
            double small = Math.Min(length, width);
            return Math.Round(big, 3) * 1e6 + small;
        }
    }

    /// <summary>Число изделий, на которое умножается количество деталей.</summary>
    public static class ProductQuantity
    {
        public const int Max = 100000;

        /// <summary>Целое от 1 до <see cref="Max"/>; пробелы по краям допускаются.</summary>
        public static bool TryParse(string text, CultureInfo culture, out int value) =>
            int.TryParse((text ?? string.Empty).Trim(), NumberStyles.Integer, culture ?? CultureInfo.CurrentCulture, out value)
            && value >= 1 && value <= Max;

        /// <summary>Сохранённое значение для показа: не меньше 1.</summary>
        public static int Normalize(int value) => Math.Max(1, Math.Min(Max, value));
    }
}
