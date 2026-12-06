using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using InvAuto.Core.Bends;
using InvAuto.Core.Preview;

namespace InvAuto.Core.Marking
{
    public enum MarkingStatus
    {
        /// <summary>Маркировка выключена.</summary>
        Off,

        /// <summary>Включена, но у детали нет обозначения.</summary>
        NoText,

        /// <summary>Текст не помещается даже минимальной высоты.</summary>
        NoRoom,

        /// <summary>Нанесена.</summary>
        Placed
    }

    /// <summary>Место маркировки, заданное вручную в окне просмотра: центр текста (мм, координаты развертки) и поворот.</summary>
    public sealed class MarkingPosition
    {
        /// <summary>Полный путь к файлу детали.</summary>
        public string PartPath { get; set; } = string.Empty;

        public double X { get; set; }
        public double Y { get; set; }

        /// <summary>Текст снизу вверх (90°). Устарело: из старых настроек, новые места пишут Angle.</summary>
        public bool Vertical { get; set; }

        /// <summary>Угол текста в градусах против часовой (в координатах развертки до поворота детали).</summary>
        public double Angle { get; set; }

        /// <summary>Угол с учётом старого признака Vertical.</summary>
        public double EffectiveAngle => Math.Abs(Angle) > 1e-12 ? Angle : Vertical ? 90 : 0;

        /// <summary>Высота текста, мм (как было при переносе; 0 — высота из параметров). Не выходит за MinHeight…Height.</summary>
        public double Height { get; set; }

        public MarkingPosition Clone() => (MarkingPosition)MemberwiseClone();
    }

    /// <summary>Итог маркировки: DXF (тот же экземпляр строки, если текст не добавлялся) и где стоит текст.</summary>
    public sealed class MarkingResult
    {
        public MarkingResult(MarkingStatus status, string dxf, FlatText text = null, bool manual = false, bool conflict = false,
            bool centerCut = false, double requestedHeight = 0)
        {
            Status = status;
            Dxf = dxf;
            Text = text;
            Manual = manual;
            Conflict = conflict;
            CenterCut = centerCut;
            RequestedHeight = requestedHeight;
        }

        public MarkingStatus Status { get; }
        public string Dxf { get; }
        public FlatText Text { get; }

        /// <summary>Место задано вручную.</summary>
        public bool Manual { get; }

        /// <summary>Ручное место не годится: текст задевает контур, отверстие или линию гиба, попал в вырез или вне детали.</summary>
        public bool Conflict { get; }

        /// <summary>Центр детали вырезан — автоматическое место смещено от центра, стоит проверить.</summary>
        public bool CenterCut { get; }

        /// <summary>Заданная высота текста (если текст уменьшен, Text.Height меньше).</summary>
        public double RequestedHeight { get; }

        public bool Shrunk => Text != null && RequestedHeight > 0 && Text.Height < RequestedHeight - 1e-9;

        /// <summary>Центр текста — для отметок замечаний на развертке.</summary>
        public Point2? Center => Text?.Center;

        /// <summary>Для панели свойств.</summary>
        public string Description
        {
            get
            {
                switch (Status)
                {
                    case MarkingStatus.NoText: return "нет обозначения";
                    case MarkingStatus.NoRoom: return "не помещается";
                    case MarkingStatus.Placed:
                        var notes = new List<string>();
                        double angle = ((Text.Angle % 360) + 360) % 360;
                        if (Math.Abs(angle - 90) < 1e-6)
                            notes.Add("вертикально");
                        else if (angle > 1e-6 && angle < 360 - 1e-6)
                            notes.Add(string.Format(CultureInfo.CurrentCulture, "под {0:0.#}°", angle));
                        if (Manual)
                            notes.Add("вручную");
                        if (Conflict)
                            notes.Add("задевает контур");
                        if (CenterCut && !Manual)
                            notes.Add("центр детали вырезан");
                        return string.Format(CultureInfo.CurrentCulture, "«{0}», {1:0.##} мм", Text.Value, Text.Height) +
                               (notes.Count > 0 ? ", " + string.Join(", ", notes) : string.Empty);
                    default: return "выкл.";
                }
            }
        }
    }

    /// <summary>
    /// Где на развертке можно ставить текст: на металле (внутри наружного контура, не в вырезе) и с отступом
    /// от контура, отверстий и линий гиба. Строится один раз для развертки — для поиска места и для проверки
    /// ручного места при перетаскивании.
    /// </summary>
    public sealed class MarkingArea
    {
        private readonly Contour _outer;
        private readonly List<Contour> _holes;
        private readonly List<(Point2 A, Point2 B)> _segments = new List<(Point2, Point2)>();

        // Сетка по габариту детали: в ячейке — номера отрезков, задевающих её. Проверка места смотрит только
        // отрезки рядом с текстом — при тысячах отверстий перебор всех отрезков на каждое место слишком долог.
        private const int GridSize = 64;
        private List<int>[] _grid;
        private List<int>[] _holeGrid;
        private double _gridX, _gridY, _cell;
        private int[] _seen;
        private int _query;

        public MarkingArea(FlatDrawing drawing)
        {
            var contours = FlatContours.Build(drawing ?? FlatDrawing.Empty);
            _outer = contours.FirstOrDefault(c => c.IsOuter);
            // Вырезы: то, что внутри них, при резке отпадает — маркировать там нельзя.
            _holes = contours.Where(c => c.Closed && !c.IsOuter).ToList();
            foreach (var p in (drawing ?? FlatDrawing.Empty).Polylines.Where(p => p.Kind == LayerKind.Profile || p.Kind == LayerKind.Bend))
            {
                for (int i = 1; i < p.Points.Count; i++)
                    _segments.Add((p.Points[i - 1], p.Points[i]));
                if (p.Closed && p.Points.Count > 2)
                    _segments.Add((p.Points[p.Points.Count - 1], p.Points[0]));
            }
            BuildGrid();
        }

        private void BuildGrid()
        {
            if (_outer == null)
                return;
            _gridX = _outer.MinX;
            _gridY = _outer.MinY;
            _cell = Math.Max(Math.Max(_outer.MaxX - _outer.MinX, _outer.MaxY - _outer.MinY) / GridSize, 1e-6);
            _grid = new List<int>[GridSize * GridSize];
            _holeGrid = new List<int>[GridSize * GridSize];
            _seen = new int[_segments.Count];
            for (int h = 0; h < _holes.Count; h++)
            {
                Cells(_holes[h].MinX, _holes[h].MinY, _holes[h].MaxX, _holes[h].MaxY, out int i0, out int j0, out int i1, out int j1);
                for (int x = i0; x <= i1; x++)
                    for (int y = j0; y <= j1; y++)
                        (_holeGrid[x * GridSize + y] ?? (_holeGrid[x * GridSize + y] = new List<int>())).Add(h);
            }
            for (int i = 0; i < _segments.Count; i++)
            {
                var (a, b) = _segments[i];
                Cells(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), out int i0, out int j0, out int i1, out int j1);
                for (int x = i0; x <= i1; x++)
                    for (int y = j0; y <= j1; y++)
                        (_grid[x * GridSize + y] ?? (_grid[x * GridSize + y] = new List<int>())).Add(i);
            }
        }

        /// <summary>Ячейки, которые задевает прямоугольник (за пределами габарита — крайние).</summary>
        private void Cells(double x0, double y0, double x1, double y1, out int i0, out int j0, out int i1, out int j1)
        {
            // NaN (вырожденная геометрия) — в первую ячейку: (int)NaN дал бы отрицательный индекс.
            int Clamp(double v) => double.IsNaN(v) ? 0 : (int)Math.Max(0, Math.Min(GridSize - 1, Math.Floor(v)));
            i0 = Clamp((x0 - _gridX) / _cell);
            i1 = Clamp((x1 - _gridX) / _cell);
            j0 = Clamp((y0 - _gridY) / _cell);
            j1 = Clamp((y1 - _gridY) / _cell);
        }

        /// <summary>Есть наружный контур — можно маркировать.</summary>
        public bool HasOuter => _outer != null;

        /// <summary>Центр габарита детали.</summary>
        public Point2 Center => _outer == null ? new Point2(0, 0) : new Point2((_outer.MinX + _outer.MaxX) / 2, (_outer.MinY + _outer.MaxY) / 2);

        /// <summary>Точка на металле: внутри наружного контура и не в вырезе.</summary>
        public bool OnMetal(Point2 p)
        {
            if (_outer == null || !_outer.Contains(p))
                return false;
            Cells(p.X, p.Y, p.X, p.Y, out int i, out int j, out _, out _);
            var holes = _holeGrid[i * GridSize + j];
            return holes == null || !holes.Any(h => _holes[h].Contains(p));
        }

        /// <summary>Центр детали вырезан (попадает в отверстие).</summary>
        public bool CenterCut => _outer != null && _holes.Any(h => h.Contains(Center));

        /// <summary>Текст (под любым углом) на металле и с отступом margin от всех линий.</summary>
        public bool Fits(FlatText text, double margin)
        {
            if (text == null || _outer == null)
                return false;
            return FitsBox(text.Center, text.Angle, text.Width, text.Height, margin);
        }

        /// <summary>Рамка w × h с центром center под углом angle — на металле и с отступом margin от всех линий.</summary>
        private bool FitsBox(Point2 center, double angle, double w, double h, double margin) =>
            // Рамку не пересекает ни одна линия — значит, она целиком там же, где её центр.
            Clear(center, angle, w / 2 + margin, h / 2 + margin) && OnMetal(center);

        /// <summary>Место для текста; null — не помещается.</summary>
        public FlatText Place(string text, MarkingOptions options)
        {
            var o = options.Normalized();
            if (_outer == null || string.IsNullOrWhiteSpace(text))
                return null;

            var center = Center;
            double sizeX = _outer.MaxX - _outer.MinX, sizeY = _outer.MaxY - _outer.MinY;
            var keys = new List<double>();
            var points = new List<Point2>();
            for (double h = o.Height; h >= o.MinHeight - 1e-9; h = h > o.MinHeight + 1e-9 ? Math.Max(o.MinHeight, h * 0.8) : 0)
            {
                double w = DxfMarking.TextWidth(text, h);
                for (int turn = 0; turn < 2; turn++)
                {
                    bool vertical = turn == 1;
                    double bw = vertical ? h : w, bh = vertical ? w : h; // габарит текста
                    // Шаг — по каждой стороне отдельно: у длинной узкой полосы шаг по длине (1/120 от 1000 мм)
                    // перескочил бы всю её ширину, и вдоль полосы проверялась бы одна линия у края.
                    double stepX = Math.Max(h / 4, sizeX / 120), stepY = Math.Max(h / 4, sizeY / 120);
                    keys.Clear();
                    points.Clear();
                    // Центр габарита — тоже кандидат (первым): у симметричных деталей текст встаёт точно посередине.
                    keys.Add(-1);
                    points.Add(center);
                    // Средние линии по X и Y — тоже: сетка с шагом может их не задеть.
                    var xs = Steps(_outer.MinX + bw / 2, _outer.MaxX - bw / 2, stepX, center.X);
                    var ys = Steps(_outer.MinY + bh / 2, _outer.MaxY - bh / 2, stepY, center.Y);
                    foreach (double x in xs)
                        foreach (double y in ys)
                        {
                            keys.Add((x - center.X) * (x - center.X) + (y - center.Y) * (y - center.Y));
                            points.Add(new Point2(x, y));
                        }

                    // Ближе к центру — раньше. Сортировка массивов в разы быстрее OrderBy, а объект текста
                    // создаётся только для найденного места: кандидатов — тысячи.
                    var keyArray = keys.ToArray();
                    var pointArray = points.ToArray();
                    var order = new int[keyArray.Length];
                    for (int i = 0; i < order.Length; i++)
                        order[i] = i;
                    Array.Sort(keyArray, order); // ключи с одинаковым расстоянием — в порядке перебора (индекс решает ниже)
                    StableTies(keyArray, order);
                    double angle = vertical ? 90 : 0;
                    foreach (int i in order)
                    {
                        if (FitsBox(pointArray[i], angle, w, h, o.Margin))
                            return DxfMarking.At(text, pointArray[i].X, pointArray[i].Y, h, angle);
                    }
                }
                if (h <= o.MinHeight + 1e-9)
                    break;
            }
            return null;
        }

        /// <summary>Значения from, from + step, … до to и середина (если она в пределах и её нет среди шагов).</summary>
        private static List<double> Steps(double from, double to, double step, double middle)
        {
            var values = new List<double>();
            for (double v = from; v <= to + 1e-9; v += step)
                values.Add(v);
            if (middle >= from - 1e-9 && middle <= to + 1e-9 && !values.Any(v => Math.Abs(v - middle) < 1e-9))
                values.Add(middle);
            return values;
        }

        /// <summary>
        /// Array.Sort неустойчив: среди кандидатов на одинаковом расстоянии от центра восстанавливаем порядок
        /// перебора (как давал OrderBy), чтобы место маркировки не менялось от версии к версии.
        /// </summary>
        private static void StableTies(double[] keys, int[] order)
        {
            int start = 0;
            for (int i = 1; i <= keys.Length; i++)
            {
                if (i < keys.Length && keys[i] == keys[start])
                    continue;
                if (i - start > 1)
                    Array.Sort(order, start, i - start);
                start = i;
            }
        }

        /// <summary>Ни один отрезок не задевает прямоугольник с центром center, углом angle и полуразмерами hw × hh.</summary>
        private bool Clear(Point2 center, double angle, double hw, double hh)
        {
            if (_grid == null)
                return true;
            double a = angle * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
            double ex = Math.Abs(cos) * hw + Math.Abs(sin) * hh, ey = Math.Abs(sin) * hw + Math.Abs(cos) * hh;
            double x0 = center.X - ex, y0 = center.Y - ey, x1 = center.X + ex, y1 = center.Y + ey;
            // Отрезки — в систему прямоугольника (центр в начале, стороны вдоль осей).
            Point2 Local(Point2 p) => new Point2((p.X - center.X) * cos + (p.Y - center.Y) * sin, -(p.X - center.X) * sin + (p.Y - center.Y) * cos);
            _query++;
            Cells(x0, y0, x1, y1, out int i0, out int j0, out int i1, out int j1);
            for (int x = i0; x <= i1; x++)
            {
                for (int y = j0; y <= j1; y++)
                {
                    var cell = _grid[x * GridSize + y];
                    if (cell == null)
                        continue;
                    foreach (int i in cell)
                    {
                        if (_seen[i] == _query)
                            continue; // отрезок в нескольких ячейках — проверяем один раз
                        _seen[i] = _query;
                        var (p, q) = _segments[i];
                        if (Math.Max(p.X, q.X) < x0 || Math.Min(p.X, q.X) > x1 || Math.Max(p.Y, q.Y) < y0 || Math.Min(p.Y, q.Y) > y1)
                            continue;
                        if (Crosses(Local(p), Local(q), -hw, -hh, hw, hh))
                            return false;
                    }
                }
            }
            return true;
        }

        /// <summary>Отрезок пересекает прямоугольник или лежит в нём (отсечение Лианга — Барски).</summary>
        private static bool Crosses(Point2 a, Point2 b, double x0, double y0, double x1, double y1)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, t0 = 0, t1 = 1;
            bool Clip(double p, double q)
            {
                if (Math.Abs(p) < 1e-15)
                    return q >= 0;
                double r = q / p;
                if (p < 0)
                {
                    if (r > t1) return false;
                    if (r > t0) t0 = r;
                }
                else
                {
                    if (r < t0) return false;
                    if (r < t1) t1 = r;
                }
                return true;
            }
            return Clip(-dx, a.X - x0) && Clip(dx, x1 - a.X) && Clip(-dy, a.Y - y0) && Clip(dy, y1 - a.Y);
        }
    }

    /// <summary>
    /// Маркировка развертки обозначением. Место — заданное вручную (окно просмотра) или найденное автоматически:
    /// как можно ближе к центру детали, на металле (внутри наружного контура и не в вырезе), с отступом от контура,
    /// отверстий и линий гиба. Сначала горизонтально, затем вертикально; не помещается — высота уменьшается (до MinHeight).
    /// </summary>
    public static class DxfMarking
    {
        /// <summary>Ширина символа относительно высоты — с запасом: шрифт выбирает программа раскроя.</summary>
        public const double CharWidth = 0.9;

        /// <summary>Цвет слоя маркировки, если слоя нет в файле (3 — зелёный).</summary>
        public const int LayerColor = 3;

        public static double TextWidth(string text, double height) => (text ?? string.Empty).Trim().Length * height * CharWidth;

        /// <summary>Текст с центром в (cx; cy) под углом angle (градусы против часовой; 90 — снизу вверх, верх букв влево).</summary>
        public static FlatText At(string text, double cx, double cy, double height, double angle)
        {
            double w = TextWidth(text, height);
            double a = angle * Math.PI / 180, ux = Math.Cos(a), uy = Math.Sin(a), nx = -uy, ny = ux;
            // Точка вставки — начало базовой линии: от центра назад на полширины и вниз на полвысоты.
            return new FlatText(text.Trim(), cx - ux * w / 2 - nx * height / 2, cy - uy * w / 2 - ny * height / 2, height, angle, w);
        }

        /// <summary>
        /// Маркировка обработанного DXF; drawing — он же, прочитанный (null — прочитать). position — место, заданное
        /// вручную: текст ставится туда высотой Height, даже если задевает контур (тогда Conflict).
        /// </summary>
        public static MarkingResult Apply(string dxf, string text, MarkingOptions options, FlatDrawing drawing = null,
            MarkingPosition position = null)
        {
            if (options == null || !options.Enabled)
                return new MarkingResult(MarkingStatus.Off, dxf);
            text = (text ?? string.Empty).Trim();
            if (text.Length == 0)
                return new MarkingResult(MarkingStatus.NoText, dxf);

            var o = options.Normalized();
            var area = new MarkingArea(drawing ?? DxfReader.Read(new StringReader(dxf)));
            if (position != null)
            {
                double height = position.Height > 0 ? Math.Max(o.MinHeight, Math.Min(o.Height, position.Height)) : o.Height;
                var manual = At(text, position.X, position.Y, height, position.EffectiveAngle);
                return new MarkingResult(MarkingStatus.Placed, DxfBendProcessor.AddText(dxf, manual, o.Layer, LayerColor), manual,
                    manual: true, conflict: !area.Fits(manual, o.Margin), requestedHeight: o.Height);
            }

            var placed = area.Place(text, o);
            return placed == null
                ? new MarkingResult(MarkingStatus.NoRoom, dxf, centerCut: area.CenterCut, requestedHeight: o.Height)
                : new MarkingResult(MarkingStatus.Placed, DxfBendProcessor.AddText(dxf, placed, o.Layer, LayerColor), placed,
                    centerCut: area.CenterCut, requestedHeight: o.Height);
        }
    }
}
