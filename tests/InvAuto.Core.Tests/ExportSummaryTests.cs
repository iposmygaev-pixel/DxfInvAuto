using System;
using System.Linq;
using InvAuto.Core.Export;
using InvAuto.Core.Marking;
using Xunit;

namespace InvAuto.Core.Tests
{
    /// <summary>Итог выгрузки: подсчёт, строка состояния, ошибки, статус строки, замечания, папки и имя отчёта.</summary>
    public class ExportSummaryTests
    {
        private static ExportResult Result(string name, ExportStatus status, string message = "") =>
            new ExportResult(new SheetMetalPart { Name = name, FullFileName = name + ".ipt" }, status, name + ".dxf", message);

        [Fact]
        public void Counts_AndStatusLine()
        {
            var summary = new ExportSummary(new[]
            {
                Result("А", ExportStatus.Exported), Result("Б", ExportStatus.Exported, "развертка создана"),
                Result("В", ExportStatus.Skipped, "нет развертки"), Result("Г", ExportStatus.Failed, "сбой")
            });
            Assert.Equal(2, summary.Exported);
            Assert.Equal(1, summary.Skipped);
            Assert.Equal(1, summary.Failed);
            Assert.Equal(@"Выгружено 2 из 4, пропущено 1, ошибок 1 · C:\DXF · отчёт Отчет.csv",
                summary.StatusLine(@"C:\DXF", System.IO.Path.Combine("C:", "DXF", "Отчет.csv")));
        }

        [Fact]
        public void StatusLine_AllExported_NoReport()
        {
            var summary = new ExportSummary(new[] { Result("А", ExportStatus.Exported) });
            Assert.Equal("Выгружено 1 из 1 · D:\\out", summary.StatusLine("D:\\out", null));
            Assert.Null(summary.FailureMessage());
        }

        [Fact]
        public void FailureMessage_ListsAtMostTen()
        {
            var results = Enumerable.Range(1, 12).Select(i => Result("Деталь " + i, ExportStatus.Failed, "ошибка " + i)).ToList();
            string message = new ExportSummary(results).FailureMessage();
            Assert.StartsWith("Не удалось выгрузить деталей: 12", message);
            Assert.Contains("• Деталь 10: ошибка 10", message);
            Assert.DoesNotContain("Деталь 11", message);
            Assert.EndsWith("\n…", message);
        }

        [Fact]
        public void EmptyResults_AreSafe()
        {
            var summary = new ExportSummary(null);
            Assert.Empty(summary.Results);
            Assert.Equal("Выгружено 0 из 0 · x", summary.StatusLine("x", ""));
        }

        [Fact]
        public void RowStatus_ExportedWithNoteIsWarning()
        {
            Assert.Equal((ExportOutcome.Ok, "Выгружено"), ExportSummary.RowStatus(Result("А", ExportStatus.Exported)));
            Assert.Equal((ExportOutcome.Warning, "Выгружено: заметка"), ExportSummary.RowStatus(Result("А", ExportStatus.Exported, "заметка")));
            Assert.Equal((ExportOutcome.Warning, "Пропущено: файл уже существует"),
                ExportSummary.RowStatus(Result("А", ExportStatus.Skipped, "файл уже существует")));
            Assert.Equal((ExportOutcome.Error, "Ошибка: сбой"), ExportSummary.RowStatus(Result("А", ExportStatus.Failed, "сбой")));
        }

        [Fact]
        public void LogLine_HasNameStatusPathAndMessage()
        {
            Assert.Equal("А: OK А.dxf ", ExportSummary.LogLine(Result("А", ExportStatus.Exported)));
            Assert.Equal("Б: Ошибка Б.dxf сбой", ExportSummary.LogLine(Result("Б", ExportStatus.Failed, "сбой")));
        }

        [Fact]
        public void CsvReportName_UsesInvariantDate() =>
            Assert.Equal("Отчет_Рама_2026-12-05_09-07.csv", ExportSummary.CsvReportName("Рама", new DateTime(2026, 12, 5, 9, 7, 30)));

        [Fact]
        public void MarkingNote_ConflictWinsOverStatus()
        {
            Assert.Equal(string.Empty, ExportNotes.Marking(null));
            Assert.Equal(string.Empty, ExportNotes.Marking(new MarkingResult(MarkingStatus.Off, "")));
            Assert.Equal("маркировка не помещается", ExportNotes.Marking(new MarkingResult(MarkingStatus.NoRoom, "")));
            Assert.Equal("нет обозначения для маркировки", ExportNotes.Marking(new MarkingResult(MarkingStatus.NoText, "")));
            Assert.Equal("маркировка задевает контур", ExportNotes.Marking(new MarkingResult(MarkingStatus.NoRoom, "", conflict: true)));
        }

        [Fact]
        public void Join_SkipsEmptyNotes()
        {
            Assert.Equal(string.Empty, ExportNotes.Join());
            Assert.Equal("a", ExportNotes.Join("", "a", null));
            Assert.Equal(ExportNotes.FlatCreated + "; маркировка не помещается", ExportNotes.Join(ExportNotes.FlatCreated, "маркировка не помещается"));
        }

        [Fact]
        public void DefaultOutputFolder_NextToAssemblyOrFallback()
        {
            string asm = System.IO.Path.Combine("proj", "Рама.iam");
            Assert.Equal(System.IO.Path.Combine("proj", "DXF"), ExportNaming.DefaultOutputFolder(asm, "desk"));
            Assert.Equal(System.IO.Path.Combine("desk", "DXF"), ExportNaming.DefaultOutputFolder("", "desk"));
            Assert.Equal(System.IO.Path.Combine("desk", "DXF"), ExportNaming.DefaultOutputFolder(null, "desk"));
        }

        [Fact]
        public void OutputFolder_SettingsWinWhenSet()
        {
            Assert.Equal("def", ExportNaming.OutputFolder(new FlatPatternExportSettings(), "def"));
            Assert.Equal("def", ExportNaming.OutputFolder(new FlatPatternExportSettings { OutputFolder = "   " }, "def"));
            Assert.Equal("out", ExportNaming.OutputFolder(new FlatPatternExportSettings { OutputFolder = " out " }, "def"));
            Assert.Equal("def", ExportNaming.OutputFolder(null, "def"));
        }

        [Fact]
        public void EffectiveBendLayers_AddsRenamedWithoutDuplicates()
        {
            Assert.Equal(new[] { "IV_BEND", "IV_BEND_DOWN" }, new FlatPatternExportSettings().EffectiveBendLayers());
            var layers = new FlatPatternExportSettings { BendUpLayer = " ГИБ ", BendDownLayer = "iv_bend" }.EffectiveBendLayers();
            Assert.Equal(new[] { "IV_BEND", "IV_BEND_DOWN", "ГИБ" }, layers);
        }
    }
}
