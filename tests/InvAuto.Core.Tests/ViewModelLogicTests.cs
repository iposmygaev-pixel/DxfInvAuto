using System.Collections.Generic;
using System.Linq;
using InvAuto.Core.Bends;
using InvAuto.Core.Marking;
using InvAuto.Core.Materials;
using InvAuto.Core.Preflight;
using InvAuto.Core.Preview;
using InvAuto.Core.Reports;
using Xunit;

namespace InvAuto.Core.Tests
{
    /// <summary>
    /// То, что показывает строка списка и панель свойств: итог проверки, материал, развертка, замечания ведомости.
    /// Раньше жило в окне плагина и проверялось только руками в Inventor.
    /// </summary>
    public class ViewModelLogicTests
    {
        private static PreflightIssue Warn(string code, string message) => new PreflightIssue(IssueSeverity.Warning, code, message);
        private static PreflightIssue Error(string code, string message) => new PreflightIssue(IssueSeverity.Error, code, message);
        private static PreflightIssue Info(string code, string message) => new PreflightIssue(IssueSeverity.Info, code, message);

        #region Итог проверки детали

        [Fact]
        public void Summary_NotChecked()
        {
            Assert.Null(PreflightIssueSummary.Worst(null));
            Assert.Equal(0, PreflightIssueSummary.Rank(null));
            Assert.Equal(string.Empty, PreflightIssueSummary.ShortText(null));
            Assert.Null(PreflightIssueSummary.ToolTip(null));
            Assert.Equal(0, PreflightIssueSummary.Dismissed(null));
        }

        [Fact]
        public void Summary_Clean()
        {
            var none = new List<PreflightIssue>();
            Assert.Null(PreflightIssueSummary.Worst(none));
            Assert.Equal(1, PreflightIssueSummary.Rank(none));
            Assert.Equal("Нет замечаний", PreflightIssueSummary.ShortText(none));
            Assert.Equal("Замечаний нет", PreflightIssueSummary.ToolTip(none));
        }

        [Fact]
        public void Summary_InfoDoesNotCount()
        {
            var issues = new[] { Info("NoFlat", "Развертка не сформирована") };
            Assert.Null(PreflightIssueSummary.Worst(issues));
            Assert.Equal(1, PreflightIssueSummary.Rank(issues));
            Assert.Equal("Нет замечаний", PreflightIssueSummary.ShortText(issues));
            Assert.Equal("• Сведения: Развертка не сформирована", PreflightIssueSummary.ToolTip(issues));
        }

        [Fact]
        public void Summary_ErrorFirst_TextCutAtDash_CountsOthers()
        {
            var issues = new[]
            {
                Warn("SmallHole", "Отверстия < 2 мм: 1 шт."),
                Error("OpenContour", "Разрыв контура: 1 шт. — проверьте развертку"),
                Warn("NoNumber", "Нет обозначения")
            };
            Assert.Equal(IssueSeverity.Error, PreflightIssueSummary.Worst(issues));
            Assert.Equal(3, PreflightIssueSummary.Rank(issues));
            Assert.Equal("Разрыв контура: 1 шт. (+2)", PreflightIssueSummary.ShortText(issues));
            Assert.Equal(3, PreflightIssueSummary.ToolTip(issues).Split('\n').Length);
        }

        [Fact]
        public void Summary_WarningsOnly_FirstInOrderAmongEqual()
        {
            var issues = new[] { Warn("A", "Первое"), Warn("B", "Второе") };
            Assert.Equal(2, PreflightIssueSummary.Rank(issues));
            Assert.Equal("Первое (+1)", PreflightIssueSummary.ShortText(issues));
        }

        [Fact]
        public void Summary_DismissedWarningsAreMentionedButNotCounted()
        {
            var issues = new[] { Warn("A", "Первое").WithDismissed(true), Warn("B", "Второе").WithDismissed(true) };
            Assert.Null(PreflightIssueSummary.Worst(issues));
            Assert.Equal(1, PreflightIssueSummary.Rank(issues));
            Assert.Equal(2, PreflightIssueSummary.Dismissed(issues));
            Assert.Equal("Нет замечаний (пропущено: 2)", PreflightIssueSummary.ShortText(issues));
            Assert.Contains("(пропущено)", PreflightIssueSummary.ToolTip(issues));
        }

        #endregion

        #region Материал детали

        private static readonly Material Steel2 = new Material { Name = "Ст3", Thickness = 2, Density = 7850 };

        [Fact]
        public void Material_CheckAndHint_ByThickness()
        {
            var m = new ResolvedMaterial(Steel2, MaterialSource.ByThickness, false);
            Assert.Equal(MaterialCheck.Ok, m.Check);
            Assert.Equal("По толщине детали: Ст3, 7850 кг/м³", m.Describe(2));
        }

        [Fact]
        public void Material_CheckAndHint_Missing()
        {
            var m = new ResolvedMaterial(null, MaterialSource.None, false);
            Assert.Equal(MaterialCheck.Missing, m.Check);
            Assert.Equal("В библиотеке нет материала толщиной 1,5 мм — добавьте его или назначьте вручную", m.Describe(1.5));
            Assert.Equal(MaterialCheck.Missing, default(ResolvedMaterial).Check);
        }

        [Fact]
        public void Material_CheckAndHint_ManualMismatch()
        {
            var m = new ResolvedMaterial(Steel2, MaterialSource.Manual, true);
            Assert.Equal(MaterialCheck.Mismatch, m.Check);
            string hint = m.Describe(3);
            Assert.StartsWith("Назначен вручную: Ст3, 2 мм, 7850 кг/м³", hint);
            Assert.Contains("не совпадает с толщиной детали (3 мм)", hint);

            Assert.Equal(MaterialCheck.Ok, new ResolvedMaterial(Steel2, MaterialSource.Manual, false).Check);
            Assert.DoesNotContain("не совпадает", new ResolvedMaterial(Steel2, MaterialSource.Manual, false).Describe(2));
        }

        #endregion

        #region Замечания ведомости

        private static readonly ResolvedMaterial Ok = new ResolvedMaterial(Steel2, MaterialSource.ByThickness, false);

        [Fact]
        public void ReportNotes_CleanPartHasNone() =>
            Assert.Equal(string.Empty, ReportNotes.For(true, FlatPreviewState.Ready, null, Ok, 2, 0));

        [Theory]
        [InlineData(false, FlatPreviewState.NoFlatPattern, "нет развертки")]
        [InlineData(true, FlatPreviewState.Failed, "ошибка развертки: сбой")]
        [InlineData(true, FlatPreviewState.NotGenerated, "развертка не сформирована")]
        public void ReportNotes_FlatProblems(bool hasFlat, FlatPreviewState state, string expected) =>
            Assert.Equal(expected, ReportNotes.For(hasFlat, state, "сбой", Ok, 2, 0));

        [Fact]
        public void ReportNotes_AllProblemsJoined()
        {
            Assert.Equal("развертка не сформирована; нет материала 1,5 мм в библиотеке; разрыв контура: 2 шт.",
                ReportNotes.For(true, FlatPreviewState.NotGenerated, null, default(ResolvedMaterial), 1.5, 2));
            Assert.Equal("материал 2 мм, деталь 3 мм",
                ReportNotes.For(true, FlatPreviewState.Ready, null, new ResolvedMaterial(Steel2, MaterialSource.Manual, true), 3, 0));
        }

        [Fact]
        public void ReportSaved_StatusLine()
        {
            var totals = new ReportGroup { Positions = 3, Quantity = 12, Mass = 15.456, Incomplete = 1 };
            Assert.Equal("Ведомость сохранена: a.xlsx и a.pdf · позиций 3, деталей 12, масса 15,46 кг · без данных: 1 поз. (см. замечания)",
                ReportNotes.Saved(new[] { "a.xlsx", "a.pdf" }, totals));
            Assert.Equal("Ведомость сохранена: a.pdf · позиций 1, деталей 2",
                ReportNotes.Saved(new[] { "a.pdf" }, new ReportGroup { Positions = 1, Quantity = 2 }));
        }

        #endregion

        #region Развертка для показа

        [Fact]
        public void FlatPreview_NotReady_RendersNothing()
        {
            foreach (var preview in new[] { FlatPreview.NotGenerated, FlatPreview.NoFlatPattern, FlatPreview.Failed("сбой") })
            {
                var (drawing, lines, marking) = preview.Render(_ => new BendLineOptions(), DxfBendProcessor.DefaultLayers,
                    new MarkingOptions { Enabled = true }, "Д-1", null);
                Assert.Null(drawing);
                Assert.Empty(lines);
                Assert.Null(marking);
            }
            Assert.Equal("сбой", FlatPreview.Failed("сбой").Error);
            Assert.Equal(FlatPreviewState.Failed, FlatPreview.Failed("сбой").State);
        }

        [Fact]
        public void FlatPreview_Ready_RendersBendLinesLikeExport()
        {
            var preview = FlatPreview.FromText(TestDxf.Inventor2004(), "x.dxf");
            Assert.Equal(FlatPreviewState.Ready, preview.State);
            Assert.Equal("x.dxf", preview.DxfPath);

            var (drawing, lines) = preview.Render(_ => new BendLineOptions(), DxfBendProcessor.DefaultLayers);
            Assert.NotNull(drawing);
            Assert.Equal(2, lines.Count);
            Assert.True((drawing.MaxX - drawing.MinX) > 199 && (drawing.MaxX - drawing.MinX) < 201);
        }

        [Fact]
        public void FlatPreview_Rotation_SwapsSize()
        {
            var preview = FlatPreview.FromText(TestDxf.Inventor2004());
            var (drawing, _) = preview.Render(null, DxfBendProcessor.DefaultLayers, 90);
            Assert.InRange((drawing.MaxX - drawing.MinX), 99, 101);
            Assert.InRange((drawing.MaxY - drawing.MinY), 199, 201);
        }

        [Fact]
        public void FlatPreview_Load_ReadsFileInDxfEncoding()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "InvAutoPreview_" + System.Guid.NewGuid().ToString("N") + ".dxf");
            try
            {
                byte[] bytes = TestDxf.Cp1251(TestDxf.Inventor2004());
                System.IO.File.WriteAllBytes(path, bytes);
                var preview = FlatPreview.Load(path);
                // Latin-1: байты кириллицы (cp1251) проходят один к одному и записываются обратно без искажений.
                Assert.Equal(bytes, DxfBendProcessor.FileEncoding.GetBytes(preview.RawText));
                Assert.Equal(path, preview.DxfPath);
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Fact]
        public void FlatPreview_FromTextRequiresText() =>
            Assert.Throws<System.ArgumentNullException>(() => FlatPreview.FromText(null));

        #endregion

        [Fact]
        public void DismissalStamp_ChangesWhenSavedOrEdited()
        {
            Assert.Equal("638000000000000000", PreflightDismissals.Stamp(638000000000000000, false));
            Assert.Equal("638000000000000000*", PreflightDismissals.Stamp(638000000000000000, true));
            Assert.NotEqual(PreflightDismissals.Stamp(1, false), PreflightDismissals.Stamp(2, false));
        }
    }
}
