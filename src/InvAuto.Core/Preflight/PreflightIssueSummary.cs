using System;
using System.Collections.Generic;
using System.Linq;

namespace InvAuto.Core.Preflight
{
    /// <summary>
    /// Итог проверки одной детали для списка: худшее замечание, текст ячейки «Проверка», подсказка, ранг для сортировки.
    /// Замечания null — деталь ещё не проверялась.
    /// </summary>
    public static class PreflightIssueSummary
    {
        /// <summary>Худшее учитываемое замечание (без «сведений» и пропущенных); null — нет или не проверялась.</summary>
        public static IssueSeverity? Worst(IReadOnlyList<PreflightIssue> issues) =>
            issues?.Where(i => i.Counts).Select(i => (IssueSeverity?)i.Severity).Max();

        public static int Dismissed(IReadOnlyList<PreflightIssue> issues) => issues?.Count(i => i.Dismissed) ?? 0;

        /// <summary>Для сортировки: 0 — не проверялась, 1 — без замечаний, 2 — предупреждения, 3 — ошибки.</summary>
        public static int Rank(IReadOnlyList<PreflightIssue> issues)
        {
            if (issues == null)
                return 0;
            var worst = Worst(issues);
            return worst == IssueSeverity.Error ? 3 : worst == IssueSeverity.Warning ? 2 : 1;
        }

        /// <summary>Текст ячейки: первое по важности замечание (до « — ») и сколько ещё.</summary>
        public static string ShortText(IReadOnlyList<PreflightIssue> issues)
        {
            if (issues == null)
                return string.Empty;
            var counted = issues.Where(i => i.Counts).ToList();
            if (counted.Count == 0)
            {
                int dismissed = Dismissed(issues);
                return dismissed > 0 ? $"Нет замечаний (пропущено: {dismissed})" : "Нет замечаний";
            }
            // Устойчиво: среди равных по важности — первое по порядку проверки.
            string first = counted.OrderByDescending(i => i.Severity).First().Message;
            int cut = first.IndexOf(" — ", StringComparison.Ordinal);
            return (cut > 0 ? first.Substring(0, cut) : first) + (counted.Count > 1 ? $" (+{counted.Count - 1})" : string.Empty);
        }

        /// <summary>Подсказка: все замечания списком; null — не проверялась.</summary>
        public static string ToolTip(IReadOnlyList<PreflightIssue> issues) => issues == null
            ? null
            : issues.Count == 0 ? "Замечаний нет" : string.Join("\n", issues.Select(i => "• " + i));
    }
}
