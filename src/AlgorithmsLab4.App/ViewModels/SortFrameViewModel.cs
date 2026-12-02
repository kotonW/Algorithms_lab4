using Avalonia.Media;

namespace AlgorithmsLab4.App.ViewModels;

public sealed record SortCell(string Text, IBrush Accent)
{
    public string Label => Text.Length switch
    {
        0 => "пусто",
        > 36 => Text[..36] + "…",
        _ => Text,
    };
}

public sealed record SortLane(string Title, IReadOnlyList<SortCell> Cells)
{
    public static SortLane Create(string title, IEnumerable<string> values, IBrush accent)
        => new(title, values.Select(value => new SortCell(value, accent)).ToArray());
}

public sealed record SortFrameViewModel(IReadOnlyList<SortLane> Lanes)
{
    public static SortFrameViewModel Empty { get; } = new([]);
}
