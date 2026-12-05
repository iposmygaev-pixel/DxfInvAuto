using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using InvAuto.Core.Marking;

namespace InvAuto.Core.Export
{
    /// <summary>Как показать итог выгрузки детали в списке.</summary>
    public enum ExportOutcome
    {
        Ok,
        Warning,
        Error
    }

    /// <summary>Итог выгрузки набора деталей: подсчёт, строка состояния, сообщение об ошибках, тексты для строки списка.</summary>
    public sealed class ExportSummary
    {
        /// <summary>Сколько ошибок перечислить в сообщении; остальные — «…».</summary>
        public const int MaxListedFailures = 10;

        public ExportSummary(IReadOnlyCollection<ExportResult> results)
        {
            Results = results ?? Array.Empty<ExportResult>();
            Exported = Results.Count(r => r.Status == ExportStatus.Exported);
            Skipped = Results.Count(r => r.Status == ExportStatus.Skipped);
            Failed = Results.Count(r => r.Status == ExportStatus.Failed);
        }

        public IReadOnlyCollection<ExportResult> Results { get; }
        public int Exported { get; }
        public int Skipped { get; }
        public int Failed { get; }

        /// <summary>«Выгружено 3 из 5, пропущено 1, ошибок 1 · папка · отчёт файл.csv».</summary>
        public string StatusLine(string folder, string reportPath) =>
            $"Выгружено {Exported} из {Results.Count}" +
            (Skipped > 0 ? $", пропущено {Skipped}" : string.Empty) +
            (Failed > 0 ? $", ошибок {Failed}" : string.Empty) +
            $" · {folder}" +
            (string.IsNullOrEmpty(reportPath) ? string.Empty : $" · отчёт {System.IO.Path.GetFileName(reportPath)}");

        /// <summary>Сообщение об ошибках выгрузки; null — ошибок нет.</summary>
        public string FailureMessage()
        {
            if (Failed == 0)
                return null;
            var lines = Results.Where(r => r.Status == ExportStatus.Failed).Take(MaxListedFailures)
                .Select(r => $"• {r.Part.Name}: {r.Message}");
            return $"Не удалось выгрузить деталей: {Failed}\n\n{string.Join("\n", lines)}" +
                   (Failed > MaxListedFailures ? "\n…" : string.Empty);
        }

        /// <summary>Строка журнала для одной детали.</summary>
        public static string LogLine(ExportResult result) =>
            $"{result.Part.Name}: {CsvReport.StatusText(result.Status)} {result.FilePath} {result.Message}";

        /// <summary>Состояние детали в колонке «Статус»: выгружено с замечанием — предупреждение.</summary>
        public static (ExportOutcome Outcome, string Text) RowStatus(ExportResult result)
        {
            switch (result.Status)
            {
                case ExportStatus.Exported:
                    return result.Message.Length > 0
                        ? (ExportOutcome.Warning, "Выгружено: " + result.Message)
                        : (ExportOutcome.Ok, "Выгружено");
                case ExportStatus.Skipped:
                    return (ExportOutcome.Warning, "Пропущено: " + result.Message);
                default:
                    return (ExportOutcome.Error, "Ошибка: " + result.Message);
            }
        }

        /// <summary>Имя CSV-отчёта выгрузки: «Отчет_Сборка_2026-12-05_14-30.csv».</summary>
        public static string CsvReportName(string assemblyName, DateTime time) =>
            $"Отчет_{assemblyName}_{time.ToString("yyyy-MM-dd_HH-mm", CultureInfo.InvariantCulture)}.csv";
    }

    /// <summary>Замечания к выгруженному файлу.</summary>
    public static class ExportNotes
    {
        public const string FlatCreated = "развертка создана автоматически, сохраните деталь";

        /// <summary>Что сказать о маркировке; пусто — всё в порядке или маркировка выключена.</summary>
        public static string Marking(MarkingResult marking)
        {
            if (marking == null)
                return string.Empty;
            if (marking.Conflict)
                return "маркировка задевает контур";
            switch (marking.Status)
            {
                case MarkingStatus.NoRoom: return "маркировка не помещается";
                case MarkingStatus.NoText: return "нет обозначения для маркировки";
                default: return string.Empty;
            }
        }

        /// <summary>Замечания через «; », пустые пропускаются.</summary>
        public static string Join(params string[] notes) =>
            string.Join("; ", (notes ?? Array.Empty<string>()).Where(n => !string.IsNullOrEmpty(n)));
    }
}
