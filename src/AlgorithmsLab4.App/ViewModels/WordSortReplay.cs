using AlgorithmsLab4.Core.Words;

namespace AlgorithmsLab4.App.ViewModels;

internal sealed record WordSortFrame(string Explanation, SortFrameViewModel Visual);

internal sealed record WordSortReplay(IReadOnlyList<WordSortFrame> Quick, IReadOnlyList<WordSortFrame> Radix)
{
    public const int WordLimit = 24;
    private const int RadixPassLimit = 64;

    public static WordSortReplay Create(string[] words)
    {
        var quickWords = words.Take(WordLimit).ToArray();
        var radixWords = (string[])quickWords.Clone();
        var first = ArrayFrame("Начинаем с исходного порядка слов.", quickWords);
        var quick = new List<WordSortFrame> { first };
        var radix = new List<WordSortFrame> { first };

        QuickSorter.Sort(quickWords, step =>
        {
            var range = quickWords.AsSpan(step.Low, step.High - step.Low + 1).ToArray();
            var lanes = new List<SortLane>
            {
                SortLane.Create($"Активный диапазон {step.Low + 1}–{step.High + 1}", range, AppPalette.Muted),
            };

            string explanation;
            if (step.Pivot is { } pivot)
            {
                lanes.Add(SortLane.Create("Опорное слово", [pivot], AppPalette.Pivot));
                lanes.Add(SortLane.Create("Меньше", quickWords[step.Low..step.LessEnd], AppPalette.Bar));
                lanes.Add(SortLane.Create("Равно", quickWords[step.LessEnd..step.Next], AppPalette.Pivot));
                lanes.Add(SortLane.Create("Ещё не проверены", quickWords[step.Next..(step.UnclassifiedEnd + 1)], AppPalette.Muted));
                lanes.Add(SortLane.Create("Больше", quickWords[(step.UnclassifiedEnd + 1)..(step.High + 1)], AppPalette.Warn));
                if (step.Current is { } current)
                {
                    var group = step.Comparison < 0 ? "Меньше" : step.Comparison > 0 ? "Больше" : "Равно";
                    explanation = $"Сравнили «{current}» с опорным «{pivot}» и отнесли к группе «{group}».";
                }
                else
                {
                    explanation = $"Выбираем среднее слово диапазона «{pivot}» в качестве опорного.";
                }
            }
            else
            {
                var prefix = quickWords[step.Low..step.Next];
                lanes.Add(new SortLane("Упорядоченная часть", prefix.Select((word, index) =>
                    new SortCell(word, step.Current != null && step.Low + index == step.LessEnd
                        ? AppPalette.Warn : AppPalette.Good)).ToArray()));
                lanes.Add(SortLane.Create("Осталось вставить", quickWords[step.Next..(step.High + 1)], AppPalette.Muted));
                explanation = step.Current is { } current
                    ? $"Вставляем «{current}» в упорядоченную часть на позицию {step.LessEnd + 1}."
                    : "В коротком диапазоне QuickSort использует сортировку вставками. Первое слово уже на месте.";
            }

            quick.Add(new WordSortFrame(explanation, new SortFrameViewModel(lanes)));
        });

        var skippedPasses = 0;
        RadixSorter.Sort(radixWords, (position, sorted) =>
        {
            if (position >= RadixPassLimit)
            {
                skippedPasses++;
                return;
            }

            var lanes = sorted.GroupBy(word => position < word.Length ? word[position] : '\0')
                .Select(group => SortLane.Create(group.Key == '\0' ? "Символ отсутствует" : $"Символ «{group.Key}»",
                    group, group.Key == '\0' ? AppPalette.Muted : AppPalette.Bar)).ToArray();
            var explanation = $"Позиция {position + 1} слева. Собираем группы по символу, сохраняя порядок слов внутри каждой группы.";
            if (skippedPasses > 0)
            {
                explanation = $"Первых проходов свёрнуто: {skippedPasses}. {explanation}";
                skippedPasses = 0;
            }

            radix.Add(new WordSortFrame(explanation, new SortFrameViewModel(lanes)));
        });

        quick.Add(ArrayFrame("QuickSort завершён.", quickWords, sorted: true));
        radix.Add(ArrayFrame("Radix sort завершён.", radixWords, sorted: true));
        return new WordSortReplay(quick, radix);
    }

    private static WordSortFrame ArrayFrame(string explanation, string[] words, bool sorted = false)
        => new(explanation, new SortFrameViewModel(
            [SortLane.Create("Порядок слов", words, sorted ? AppPalette.Good : AppPalette.Muted)]));
}
