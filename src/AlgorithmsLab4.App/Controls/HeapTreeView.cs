using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AlgorithmsLab4.App.ViewModels;
using System.Globalization;

namespace AlgorithmsLab4.App.Controls;

/// <summary>Состояние вершины пирамиды в текущем шаге сортировки.</summary>
public enum HeapNodeState
{
    /// <summary>Обычная вершина — её ещё не трогали.</summary>
    Normal,

    /// <summary>Вершина участвует в сравнении.</summary>
    Compare,

    /// <summary>Вершина участвует в перестановке.</summary>
    Swap,

    /// <summary>Выбранный опорный элемент (для пирамиды не используется, оставлено для единообразия).</summary>
    Pivot,

    /// <summary>Элемент уже стоит на своём окончательном месте.</summary>
    Sorted,
}

/// <summary>Одна вершина дерева: индекс в массиве, значение и подсветка.</summary>
public sealed record HeapTreeItem(int Index, int Value, HeapNodeState State);

/// <summary>
/// Рисует массив в виде двоичной пирамиды: вершина i соединена с детьми
/// 2i+1 и 2i+2. Используется в задании 1, чтобы по шагам показать построение
/// пирамиды и извлечение максимума при HeapSort.
/// </summary>
public sealed class HeapTreeView : Control
{
    /// <summary>Больше вершин рисовать бессмысленно: подписи сливаются.</summary>
    public const int MaxNodes = 31;

    public static readonly StyledProperty<IReadOnlyList<HeapTreeItem>?> ItemsProperty =
        AvaloniaProperty.Register<HeapTreeView, IReadOnlyList<HeapTreeItem>?>(nameof(Items));

    private const double SidePadding = 26;
    private const double TopPadding = 20;
    private const double BottomPadding = 30;

    private static readonly Typeface NodeTypeface = new("Inter");
    private static readonly Typeface IndexTypeface = new("Cascadia Mono,Consolas,Menlo,monospace");
    private static readonly IBrush EdgeBrush = new SolidColorBrush(Color.Parse("#3C4A63"));
    private static readonly IBrush NormalTextBrush = Brushes.White;
    private static readonly IBrush DarkTextBrush = new SolidColorBrush(Color.Parse("#101828"));
    private static readonly IBrush IndexBrush = new SolidColorBrush(Color.Parse("#8E9AAF"));

    static HeapTreeView()
    {
        // При смене списка вершин элемент управления перерисовывается автоматически.
        AffectsRender<HeapTreeView>(ItemsProperty);
    }

    public IReadOnlyList<HeapTreeItem>? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var items = Items;
        if (items is null || items.Count == 0)
        {
            return;
        }

        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        // Для каждой вершины вычисляем уровень и порядковый номер на уровне.
        var depths = new int[items.Count];
        var orders = new int[items.Count];
        var maxDepth = 0;
        for (var index = 0; index < items.Count; index++)
        {
            var parent = index;
            var depth = 0;
            while (parent > 0)
            {
                parent = (parent - 1) / 2;
                depth++;
            }

            depths[index] = depth;
            orders[index] = index - ((1 << depth) - 1);
            maxDepth = Math.Max(maxDepth, depth);
        }

        // Самый широкий уровень задаёт размер кружка: на нём вершины стоят теснее всего.
        var widestLevel = 1;
        for (var depth = 0; depth <= maxDepth; depth++)
        {
            var first = (1 << depth) - 1;
            widestLevel = Math.Max(widestLevel, Math.Min(items.Count - first, 1 << depth));
        }

        var usableWidth = Math.Max(1, width - (2 * SidePadding));
        var usableHeight = Math.Max(1, height - TopPadding - BottomPadding);
        var radius = Math.Clamp(
            Math.Min(usableWidth / widestLevel * 0.34, usableHeight / Math.Max(1, maxDepth) * 0.30),
            9,
            17);
        var levelStep = maxDepth == 0
            ? 0
            : Math.Max(1, (height - TopPadding - BottomPadding - (2 * radius)) / maxDepth);

        var centers = new Point[items.Count];
        for (var index = 0; index < items.Count; index++)
        {
            var levelCount = 1 << depths[index];
            var x = SidePadding + ((orders[index] + 0.5) / levelCount * usableWidth);
            var y = TopPadding + radius + (depths[index] * levelStep);
            centers[index] = new Point(x, y);
        }

        // Сначала рёбра, чтобы кружки нарисовались поверх линий.
        var edgePen = new Pen(EdgeBrush, 1.3);
        for (var index = 1; index < items.Count; index++)
        {
            var parent = (index - 1) / 2;
            context.DrawLine(edgePen, centers[parent], centers[index]);
        }

        var valueFontSize = Math.Clamp(radius * 0.95, 9, 13);
        var indexFontSize = Math.Clamp(radius * 0.58, 7, 9.5);

        foreach (var item in items)
        {
            var center = centers[item.Index];
            var fill = item.State switch
            {
                HeapNodeState.Compare => AppPalette.Compare,
                HeapNodeState.Swap => AppPalette.Swap,
                HeapNodeState.Pivot => AppPalette.Pivot,
                HeapNodeState.Sorted => AppPalette.Sorted,
                _ => AppPalette.Bar,
            };
            var textBrush = item.State == HeapNodeState.Normal ? NormalTextBrush : DarkTextBrush;

            context.DrawEllipse(fill, null, center, radius, radius);

            var valueText = new FormattedText(
                item.Value.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                NodeTypeface,
                valueFontSize,
                textBrush);
            context.DrawText(
                valueText,
                new Point(center.X - (valueText.Width / 2), center.Y - (valueText.Height / 2)));

            // Маленький индекс под кружком помогает сопоставить дерево с массивом.
            var indexText = new FormattedText(
                $"a[{item.Index}]",
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                IndexTypeface,
                indexFontSize,
                IndexBrush);
            context.DrawText(
                indexText,
                new Point(center.X - (indexText.Width / 2), center.Y + radius + 1));
        }
    }
}
