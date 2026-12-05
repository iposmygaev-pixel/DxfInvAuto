using System;
using System.Collections.Generic;
using InvAuto.Core.Bends;
using InvAuto.Core.Flat;
using InvAuto.Core.Marking;
using IO = System.IO;

namespace InvAuto.Core.Preview
{
    public enum FlatPreviewState
    {
        /// <summary>Развертка ещё не сформирована (или устарела).</summary>
        NotGenerated,
        Ready,
        /// <summary>В детали нет развертки.</summary>
        NoFlatPattern,
        Failed
    }

    /// <summary>Сформированная развертка: «сырой» DXF транслятора, до обработки линий гиба.</summary>
    public sealed class FlatPreview
    {
        private FlatPreview(FlatPreviewState state, string rawText, string dxfPath, string error)
        {
            State = state;
            RawText = rawText;
            DxfPath = dxfPath;
            Error = error;
        }

        public FlatPreviewState State { get; }

        /// <summary>Текст DXF до обработки линий гиба.</summary>
        public string RawText { get; }

        /// <summary>DXF в кэше — его же сможет открыть окно просмотра развертки.</summary>
        public string DxfPath { get; }

        public string Error { get; }

        public static FlatPreview NotGenerated { get; } = new FlatPreview(FlatPreviewState.NotGenerated, null, null, null);
        public static FlatPreview NoFlatPattern { get; } = new FlatPreview(FlatPreviewState.NoFlatPattern, null, null, null);
        public static FlatPreview Failed(string error) => new FlatPreview(FlatPreviewState.Failed, null, null, error);

        public static FlatPreview Load(string path) =>
            new FlatPreview(FlatPreviewState.Ready, IO.File.ReadAllText(path, DxfBendProcessor.FileEncoding), path, null);

        /// <summary>Готовая развертка из текста DXF (без файла) — для расчётов и тестов.</summary>
        public static FlatPreview FromText(string rawText, string dxfPath = null) =>
            new FlatPreview(FlatPreviewState.Ready, rawText ?? throw new ArgumentNullException(nameof(rawText)), dxfPath, null);

        /// <summary>
        /// Развертка для показа: линии гиба обработаны так же, как будут при выгрузке
        /// (resolve — параметры каждой линии с учётом настроек линии, детали и общих).
        /// </summary>
        public (FlatDrawing Drawing, IReadOnlyList<ProcessedBendLine> BendLines) Render(
            Func<BendLineInfo, BendLineOptions> resolve, IEnumerable<string> bendLayers, double rotation = 0)
        {
            var (drawing, lines, _) = Render(resolve, bendLayers, null, null, null, rotation);
            return (drawing, lines);
        }

        /// <summary>То же с маркировкой: текст ставится так же, как при выгрузке, и показывается на развертке.</summary>
        public (FlatDrawing Drawing, IReadOnlyList<ProcessedBendLine> BendLines, MarkingResult Marking) Render(
            Func<BendLineInfo, BendLineOptions> resolve, IEnumerable<string> bendLayers, MarkingOptions marking, string markingText,
            MarkingPosition position, double rotation = 0)
        {
            if (State != FlatPreviewState.Ready)
                return (null, Array.Empty<ProcessedBendLine>(), null);

            // Тот же конвейер, что при выгрузке: линии гиба → поворот → маркировка. Законцовки — красным поверх контура.
            var result = FlatPipeline.Run(RawText, new FlatRequest
            {
                Bends = resolve, BendLayers = bendLayers, Rotation = rotation,
                Marking = marking, MarkingText = markingText, MarkingPosition = position
            }, withDrawing: true);
            return (result.Drawing, result.BendLines, result.Marking);
        }
    }
}
