using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using InvAuto.Core.Bends;
using InvAuto.Core.Flat;
using InvAuto.Core.Logging;
using InvAuto.Core.Materials;
using InvAuto.Core.Measuring;
using InvAuto.Core.Preview;
using InvAuto.Core.Reports;
using InvAuto.Core.Settings;
using Xunit;

namespace InvAuto.Core.Tests
{
    /// <summary>
    /// Пограничные случаи Core: безопасное чтение XML, разбор чисел DXF, поворот законцовок, очистка логов,
    /// резервные копии библиотеки, подсказки и подписи измерений.
    /// </summary>
    public class CoreEdgeCaseTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "InvAutoEdge_" + Guid.NewGuid().ToString("N"));

        public CoreEdgeCaseTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            if (Directory.Exists(_dir))
                Directory.Delete(_dir, true);
        }

        public sealed class Sample
        {
            public string Name { get; set; } = "по умолчанию";
            public int Count { get; set; }
        }

        #region SafeXml

        private static MemoryStream Utf8(string text) => new MemoryStream(Encoding.UTF8.GetBytes(text));

        [Fact]
        public void SafeXml_ReadsOrdinaryXml_IgnoringComments()
        {
            var sample = SafeXml.Deserialize<Sample>(Utf8(
                "<?xml version=\"1.0\" encoding=\"utf-8\"?><!-- комментарий --><Sample><Name>Лист</Name><Count>3</Count></Sample>"));

            Assert.Equal("Лист", sample.Name);
            Assert.Equal(3, sample.Count);
        }

        [Fact]
        public void SafeXml_RejectsDtd_EntityBomb()
        {
            const string bomb =
                "<?xml version=\"1.0\"?><!DOCTYPE Sample [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\">]>" +
                "<Sample><Name>&b;</Name></Sample>";

            var ex = Assert.ThrowsAny<Exception>(() => SafeXml.Deserialize<Sample>(Utf8(bomb)));
            Assert.True(ex is XmlException || ex.InnerException is XmlException);
        }

        [Fact]
        public void SafeXml_RejectsExternalEntity()
        {
            string secret = Path.Combine(_dir, "secret.txt");
            File.WriteAllText(secret, "секрет");
            string xml = "<?xml version=\"1.0\"?><!DOCTYPE Sample [<!ENTITY x SYSTEM \"" + new Uri(secret).AbsoluteUri + "\">]>" +
                         "<Sample><Name>&x;</Name></Sample>";

            Assert.ThrowsAny<Exception>(() => SafeXml.Deserialize<Sample>(Utf8(xml)));
        }

        [Fact]
        public void SettingsStore_FileWithDtd_GivesDefaults_AndKeepsCopy()
        {
            var store = new XmlSettingsStore(_dir, new FileLogger(Path.Combine(_dir, "logs")));
            File.WriteAllText(Path.Combine(_dir, "s.xml"),
                "<?xml version=\"1.0\"?><!DOCTYPE Sample [<!ENTITY a \"x\">]><Sample><Name>&a;</Name></Sample>");

            var loaded = store.Load<Sample>("s");

            Assert.Equal("по умолчанию", loaded.Name);
            Assert.Equal(_dir, store.Folder);
            Assert.Single(Directory.GetFiles(Path.Combine(_dir, "backup"), "s_*_повреждён.xml"));
            Assert.True(File.Exists(Path.Combine(_dir, "s.xml"))); // исходный файл не тронут
        }

        [Fact]
        public void SettingsStore_RoundTrip_ThroughSafeReader()
        {
            var store = new XmlSettingsStore(_dir, new FileLogger(Path.Combine(_dir, "logs")));
            store.Save("s", new Sample { Name = "Сталь; «кавычки» & <теги>", Count = 7 });
            store.Save("s", new Sample { Name = "Второе", Count = 8 }); // замена существующего файла

            var loaded = store.Load<Sample>("s");
            Assert.Equal("Второе", loaded.Name);
            Assert.Equal(8, loaded.Count);
        }

        [Fact]
        public void MaterialLibrary_ImportXmlWithDtd_Throws()
        {
            string path = Path.Combine(_dir, "lib.xml");
            File.WriteAllText(path, "<?xml version=\"1.0\"?><!DOCTYPE MaterialLibrary [<!ENTITY a \"x\">]><MaterialLibrary />");

            Assert.ThrowsAny<Exception>(() => MaterialLibraryStore.Import(path));
        }

        #endregion

        #region DxfNumber

        [Theory]
        [InlineData("1.5", 1.5)]
        [InlineData("  -2.25  ", -2.25)]
        [InlineData("1e3", 1000)]
        [InlineData("1.0E-2", 0.01)]
        [InlineData("", 0)]
        [InlineData("abc", 0)]
        [InlineData(null, 0)]
        public void DxfNumber_IsInvariant_AndZeroForGarbage(string text, double expected)
        {
            Assert.Equal(expected, DxfNumber.Parse(text), 12);
        }

        [Fact]
        public void DxfNumber_CommaIsNotDecimalSeparator_EvenInRussianCulture()
        {
            // Тесты идут в ru-RU: запятая здесь — разделитель тысяч в инвариантной культуре, а не дробная часть.
            Assert.NotEqual(1.5, DxfNumber.Parse("1,5"));
        }

        #endregion

        #region Поворот развертки с законцовками

        [Fact]
        public void Pipeline_RotatesEndFeatures_WithDrawing()
        {
            var options = new BendLineOptions { Mode = BendLineMode.Keep, EndShape = BendEndShape.Circle, EndSize = 4 };
            var flat = FlatPipeline.Run(TestDxf.Inventor2004(), new FlatRequest { Bends = _ => options }, withDrawing: true);
            var turned = FlatPipeline.Run(TestDxf.Inventor2004(), new FlatRequest { Bends = _ => options, Rotation = 90 }, withDrawing: true);

            Assert.NotEmpty(flat.EndFeatures);
            Assert.Equal(flat.EndFeatures.Count, turned.EndFeatures.Count);
            for (int i = 0; i < flat.EndFeatures.Count; i++)
            {
                var a = flat.EndFeatures[i].Points;
                var b = turned.EndFeatures[i].Points;
                Assert.Equal(a.Count, b.Count);
                for (int k = 0; k < a.Count; k++)
                {
                    var (x, y) = FlatPipeline.Turn(a[k].X, a[k].Y, 90);
                    Assert.Equal(x, b[k].X, 6);
                    Assert.Equal(y, b[k].Y, 6);
                }
                Assert.Equal(flat.EndFeatures[i].Closed, turned.EndFeatures[i].Closed);
            }
            Assert.NotNull(turned.Drawing);
        }

        [Fact]
        public void Pipeline_FullTurn_KeepsEndFeaturesAsIs()
        {
            var options = new BendLineOptions { Mode = BendLineMode.Keep, EndShape = BendEndShape.Square, EndSize = 4 };
            var flat = FlatPipeline.Run(TestDxf.Inventor2004(), new FlatRequest { Bends = _ => options, Rotation = 360 }, withDrawing: false);

            Assert.NotEmpty(flat.EndFeatures);
            Assert.Null(flat.Drawing);
        }

        [Fact]
        public void Pipeline_NullRequest_ReturnsSameText()
        {
            string raw = TestDxf.Inventor2004();
            var result = FlatPipeline.Run(raw, null, withDrawing: false);

            Assert.Same(raw, result.Dxf);
            Assert.Empty(result.BendLines);
            Assert.Empty(result.EndFeatures);
        }

        [Fact]
        public void ToDrawing_WithoutRotation_ReturnsSamePosition()
        {
            var position = new InvAuto.Core.Marking.MarkingPosition { X = 10, Y = 5, Height = 3 };
            Assert.Same(position, FlatPipeline.ToDrawing(position, 0));
            Assert.Same(position, FlatPipeline.ToDrawing(position, 720));
            Assert.Null(FlatPipeline.ToDrawing(null, 90));
        }

        #endregion

        #region Лог

        [Fact]
        public void Logger_Cleanup_RemovesOnlyOldLogs()
        {
            string folder = Path.Combine(_dir, "logs");
            var log = new FileLogger(folder);
            Assert.Equal(0, log.Cleanup(TimeSpan.FromDays(1))); // папки ещё нет

            log.Info("сообщение");
            Assert.True(File.Exists(log.CurrentLogFile));
            string old = Path.Combine(folder, "2000-01-01.log");
            File.WriteAllText(old, "старый");
            File.SetLastWriteTime(old, DateTime.Now.AddDays(-40));
            string other = Path.Combine(folder, "notes.txt");
            File.WriteAllText(other, "не лог");
            File.SetLastWriteTime(other, DateTime.Now.AddDays(-40));

            Assert.Equal(1, log.Cleanup(TimeSpan.FromDays(30)));
            Assert.False(File.Exists(old));
            Assert.True(File.Exists(other));
            Assert.True(File.Exists(log.CurrentLogFile));
            Assert.Equal(folder, log.Folder);
        }

        [Fact]
        public void Logger_FileName_IsInvariantDate()
        {
            var log = new FileLogger(_dir);
            string name = Path.GetFileNameWithoutExtension(log.CurrentLogFile);
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", name);
        }

        #endregion

        #region Библиотека материалов

        [Fact]
        public void Library_Backups_KeepOnlyNewest()
        {
            var store = new MaterialLibraryStore(_dir, new FileLogger(Path.Combine(_dir, "logs")));
            var library = store.Load(); // стартовая
            Directory.CreateDirectory(store.BackupFolder);
            for (int i = 0; i < MaterialLibraryStore.MaxBackups + 5; i++)
            {
                string f = Path.Combine(store.BackupFolder, $"materials_2000-01-01_00-00-{i:00}.xml");
                File.WriteAllText(f, "<MaterialLibrary />");
                File.SetLastWriteTimeUtc(f, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i));
            }
            string foreign = Path.Combine(store.BackupFolder, "чужой.xml");
            File.WriteAllText(foreign, "x");

            store.Save(library);

            var backups = Directory.GetFiles(store.BackupFolder, "materials_*.xml");
            Assert.Equal(MaterialLibraryStore.MaxBackups, backups.Length);
            Assert.DoesNotContain(backups, f => f.EndsWith("00-00-00.xml", StringComparison.Ordinal)); // самые старые ушли
            Assert.True(File.Exists(foreign));
            Assert.True(File.Exists(store.FilePath));
        }

        [Fact]
        public void Library_DamagedFile_ThrowsAndIsNotOverwritten()
        {
            var store = new MaterialLibraryStore(_dir, new FileLogger(Path.Combine(_dir, "logs")));
            Directory.CreateDirectory(store.Folder);
            File.WriteAllText(store.FilePath, "<MaterialLibrary><испорчено");

            var ex = Assert.Throws<MaterialLibraryException>(() => store.Load());
            Assert.Contains(store.FilePath, ex.Message);
            Assert.NotNull(ex.InnerException);
            Assert.Equal("<MaterialLibrary><испорчено", File.ReadAllText(store.FilePath));
        }

        [Fact]
        public void Library_ImportCsvWithControlCharacters_CanBeSaved()
        {
            string csv = Path.Combine(_dir, "lib.csv");
            File.WriteAllText(csv, "Сталь\u0001 08пс\u000B;2;7850;да\n", new UTF8Encoding(true));
            var imported = MaterialLibraryStore.Import(csv);
            Assert.Equal("Сталь 08пс", imported.Materials[0].Name);

            var store = new MaterialLibraryStore(_dir, new FileLogger(Path.Combine(_dir, "logs")));
            store.Save(imported); // XmlSerializer не принял бы \u0001
            Assert.Equal("Сталь 08пс", store.Load().Materials[0].Name);
        }

        [Fact]
        public void Library_Csv_TooFewColumns_NamesLine()
        {
            var ex = Assert.Throws<FormatException>(() => MaterialLibraryStore.FromCsv("Наименование;Толщина\r\nСталь;2\r\n"));
            Assert.Contains("Строка 2", ex.Message);
        }

        [Fact]
        public void Library_Csv_QuotedCells_AndYesVariants()
        {
            var lib = MaterialLibraryStore.FromCsv(
                "\"Сталь \"\"08пс\"\"; холоднокатаная\";1,5;7850;+\n" +
                "Алюминий;2.0;2700;yes\n" +
                "Медь;1;8900;нет\n");

            Assert.Equal("Сталь \"08пс\"; холоднокатаная", lib.Materials[0].Name);
            Assert.Equal(1.5, lib.Materials[0].Thickness);
            Assert.True(lib.Materials[0].IsDefault);
            Assert.True(lib.Materials[1].IsDefault);
            Assert.False(lib.Materials[2].IsDefault);

            string csv = MaterialLibraryStore.ToCsv(lib);
            Assert.Contains("\"Сталь \"\"08пс\"\"; холоднокатаная\";1,5;7850;да", csv);
        }

        #endregion

        #region Измерения

        private static FlatDrawing Square() => DxfReader.Read(new StringReader(
            "0\nSECTION\n2\nENTITIES\n" +
            "0\nLWPOLYLINE\n8\nIV_OUTER_PROFILE\n90\n4\n70\n1\n10\n0\n20\n0\n10\n100\n20\n0\n10\n100\n20\n100\n10\n0\n20\n100\n" +
            "0\nENDSEC\n0\nEOF\n"));

        [Fact]
        public void Session_Prompts_FollowProgress()
        {
            var session = new MeasureSession();
            Assert.Equal(string.Empty, session.Prompt);
            Assert.False(session.HasDrawing);

            session.SetDrawing(Square());
            Assert.True(session.HasDrawing);
            session.SetMode(MeasureMode.Distance);
            Assert.Contains("первую точку", session.Prompt);
            session.Click(new Point2(0, 0), 1);
            Assert.Contains("вторую точку", session.Prompt);

            session.SetMode(MeasureMode.Angle);
            Assert.Contains("первый отрезок", session.Prompt);
            session.Click(new Point2(50, 0.2), 1);
            Assert.Contains("второй отрезок", session.Prompt);
        }

        [Fact]
        public void Session_LeaveRemoveAndEmptyDrawing()
        {
            var session = new MeasureSession();
            session.SetDrawing(Square());
            session.SetMode(MeasureMode.Distance);
            session.Click(new Point2(0, 0), 1);
            session.Move(new Point2(100, 0), 1);
            Assert.NotNull(session.Preview);
            Assert.NotNull(session.Hover);

            session.Leave();
            Assert.Null(session.Preview);
            Assert.Null(session.Hover);
            Assert.Null(session.HoverLine);

            var m = session.Click(new Point2(100, 0), 1);
            Assert.Single(session.Results);
            session.Remove(m);
            Assert.Empty(session.Results);

            session.SetDrawing(new FlatDrawing(Array.Empty<Polyline2>()));
            Assert.False(session.HasDrawing);
            session.Move(new Point2(0, 0), 1);
            Assert.Null(session.Hover);
        }

        [Fact]
        public void Measurement_Labels_UseUserCulture()
        {
            var session = new MeasureSession();
            session.SetDrawing(Square());
            session.SetMode(MeasureMode.Distance);
            session.Click(new Point2(0, 0), 1);
            var d = Assert.IsType<DistanceMeasurement>(session.Click(new Point2(100, 100), 1));

            Assert.Equal("141,42 мм", d.Label);
            Assert.Equal("Расстояние 141,42 мм · ΔX 100 · ΔY 100", d.Text);

            session.SetMode(MeasureMode.Angle);
            session.Click(new Point2(50, 0.2), 1);
            var a = Assert.IsType<AngleMeasurement>(session.Click(new Point2(100.2, 50), 1));
            Assert.Equal("90°", a.Label);
            Assert.Equal("Угол 90° · смежный 90°", a.Text);
        }

        [Fact]
        public void Measurement_Parallel_LabelShowsDistance()
        {
            var session = new MeasureSession();
            session.SetDrawing(Square());
            session.SetMode(MeasureMode.Angle);
            session.Click(new Point2(50, 0.2), 1);
            var a = Assert.IsType<AngleMeasurement>(session.Click(new Point2(50, 99.8), 1));

            Assert.True(a.IsParallel);
            Assert.Equal("∥ 100 мм", a.Label);
            Assert.Contains("параллельны", a.Text);
        }

        [Theory]
        [InlineData(SnapKind.Endpoint, "конечная точка")]
        [InlineData(SnapKind.Midpoint, "середина")]
        [InlineData(SnapKind.Center, "центр")]
        [InlineData(SnapKind.Nearest, "на линии")]
        [InlineData(SnapKind.None, "без привязки")]
        public void Snap_KindNames(SnapKind kind, string name)
        {
            Assert.Equal(name, new SnapResult(new Point2(0, 0), kind).KindName);
        }

        #endregion

        #region Контуры

        private static Contour Rect(double x, double y, double w, double h) =>
            new Contour(new[] { new Point2(x, y), new Point2(x + w, y), new Point2(x + w, y + h), new Point2(x, y + h) }, true);

        [Fact]
        public void Contour_Empty_HasZeroGeometry()
        {
            var c = new Contour(Array.Empty<Point2>(), true);
            Assert.Equal(0, c.Area);
            Assert.Equal(0, c.Length);
            Assert.False(c.Contains(new Point2(0, 0)));
        }

        [Fact]
        public void Contour_LengthAreaAndSize()
        {
            var closed = Rect(0, 0, 40, 10);
            Assert.Equal(100, closed.Length, 9);
            Assert.Equal(400, closed.Area, 9);
            Assert.Equal(10, closed.Size, 9);
            Assert.Equal(new Point2(20, 5), closed.Center);

            var open = new Contour(new[] { new Point2(0, 0), new Point2(40, 0), new Point2(40, 10) }, false);
            Assert.Equal(50, open.Length, 9);
            Assert.Equal(0, open.Area);
            Assert.False(open.Contains(new Point2(39, 1)));
        }

        [Fact]
        public void Contour_FractionInside()
        {
            var plate = Rect(0, 0, 100, 100);
            Assert.Equal(1, Rect(10, 10, 5, 5).FractionInside(plate));      // целиком внутри
            Assert.Equal(0.5, Rect(-5, 40, 10, 10).FractionInside(plate), 2); // половина на краю
            Assert.Equal(0, Rect(200, 200, 5, 5).FractionInside(plate));
            Assert.Equal(0, Rect(0, 0, 5, 5).FractionInside(null));
            var open = new Contour(new[] { new Point2(0, 0), new Point2(5, 5) }, false);
            Assert.Equal(0, open.FractionInside(plate));
            Assert.Equal(0, Rect(0, 0, 5, 5).FractionInside(open));
        }

        [Fact]
        public void Contour_DistanceToSegment()
        {
            var c = Rect(0, 0, 10, 10);
            Assert.Equal(5, c.DistanceTo(new Point2(15, 0), new Point2(15, 10)), 9);
            Assert.Equal(0, c.DistanceTo(new Point2(5, -5), new Point2(5, 15)));
            Assert.Equal(1, c.DistanceTo(new Point2(1, 5), new Point2(9, 5)), 9); // внутри — до ближайшей стороны

            var open = new Contour(new[] { new Point2(0, 0), new Point2(10, 0) }, false);
            Assert.Equal(3, open.DistanceTo(new Point2(5, 3), new Point2(6, 3)), 9);
        }

        [Fact]
        public void Contours_EmptyDrawing_IsEmpty()
        {
            Assert.Empty(FlatContours.Build(null));
            Assert.Empty(FlatContours.Build(new FlatDrawing(Array.Empty<Polyline2>())));
        }

        #endregion

        #region Испорченные файлы и опечатки

        private static FlatDrawing ReadEntities(string entities) =>
            DxfReader.Read(new StringReader("0\nSECTION\n2\nENTITIES\n" + entities + "0\nENDSEC\n0\nEOF\n"));

        [Theory]
        [InlineData("NaN")]
        [InlineData("Infinity")]
        [InlineData("-Infinity")]
        [InlineData("1e400")]
        public void DxfNumber_NonFinite_IsZero(string text)
        {
            Assert.Equal(0, DxfNumber.Parse(text));
            Assert.False(DxfNumber.TryParse(text, out _));
        }

        [Theory]
        [InlineData(0, 90, Math.PI / 2)]
        [InlineData(270, 90, Math.PI)]       // через 0°
        [InlineData(30, 30, 2 * Math.PI)]    // совпадающие углы — полная окружность
        [InlineData(0, 360, 2 * Math.PI)]
        [InlineData(0, 1e9, 1e9 % 360 * Math.PI / 180)] // за пределами оборота — остаток, а не миллионы точек
        public void ArcSweep_StaysWithinOneTurn(double startDeg, double endDeg, double expected)
        {
            double sweep = DxfReader.Sweep(startDeg * Math.PI / 180, endDeg * Math.PI / 180);
            Assert.InRange(sweep, 1e-12, 2 * Math.PI + 1e-9);
            Assert.Equal(expected, sweep, 6);
        }

        [Fact]
        public void Reader_ArcAndEllipseWithHugeAngles_StayBounded()
        {
            var drawing = ReadEntities(
                "0\nARC\n8\nIV_OUTER_PROFILE\n10\n0\n20\n0\n40\n5\n50\n0\n51\n1e300\n" +
                "0\nELLIPSE\n8\nIV_OUTER_PROFILE\n10\n0\n20\n0\n11\n10\n21\n0\n40\n0.5\n41\n0\n42\n1e12\n");

            Assert.Equal(2, drawing.Polylines.Count);
            Assert.All(drawing.Polylines, p => Assert.InRange(p.Points.Count, 2, 1000));
        }

        [Fact]
        public void Reader_NaNCoordinates_BecomeZero_AndMarkingDoesNotCrash()
        {
            string plate =
                "0\nLWPOLYLINE\n8\nIV_OUTER_PROFILE\n90\n4\n70\n1\n10\n0\n20\n0\n10\n100\n20\n0\n10\n100\n20\n50\n10\n0\n20\n50\n" +
                "0\nLINE\n8\nIV_OUTER_PROFILE\n10\nNaN\n20\n1e308\n11\n-1e308\n21\nInfinity\n";
            var drawing = ReadEntities(plate);
            Assert.All(drawing.Polylines.SelectMany(p => p.Points), q => Assert.True(!double.IsNaN(q.X) && !double.IsInfinity(q.Y)));

            var area = new InvAuto.Core.Marking.MarkingArea(drawing);
            Assert.True(area.HasOuter);
        }

        [Fact]
        public void Dashed_TypoInLengths_KeepsLineWhole()
        {
            var o = new BendLineOptions { Mode = BendLineMode.Dashed, DashLength = 0.001, BridgeLength = 0.001 };
            var layout = BendLineStrategies.Layout(3000, o);

            Assert.Single(layout.Segments);
            Assert.Contains("больше", layout.Description);

            var byCount = new BendLineOptions { Mode = BendLineMode.Dashed, Spec = DashSpec.Count, DashCount = 1000000, DashLength = 0.0001 };
            Assert.Single(BendLineStrategies.Layout(3000, byCount).Segments);

            // Обычные значения не затронуты.
            var normal = new BendLineOptions { Mode = BendLineMode.Dashed, DashLength = 1, BridgeLength = 1 };
            Assert.InRange(BendLineStrategies.Layout(3000, normal).Segments.Count, 1000, 1600);
        }

        [Theory]
        [InlineData("NaN")]
        [InlineData("Infinity")]
        [InlineData("∞")]
        public void NumberText_RejectsNonFinite(string text)
        {
            Assert.False(InvAuto.Core.Formatting.NumberText.TryParse(text, out _));
            Assert.Null(InvAuto.Core.Formatting.NumberText.Parse(text));
        }

        [Fact]
        public void Geometry_Sign_NaNIsZero()
        {
            Assert.Equal(0, Geometry2.Sign(double.NaN));
            Assert.Equal(1, Geometry2.Sign(0.5));
            Assert.Equal(-1, Geometry2.Sign(-2));
            Assert.Equal(0, Geometry2.Sign(0));
        }

        #endregion

        [Fact]
        public void ReportSettings_Defaults()
        {
            var s = new ReportSettings();
            Assert.Equal(ProductionReport.DefaultTitle, s.Title);
            Assert.True(s.IncludeFlats && s.OnlyChecked && s.Excel && s.Pdf && s.OpenAfterSave);
            Assert.Equal(string.Empty, s.LastFolder);
        }
    }
}
