using AlgorithmsLab4.Core.Sorting;

namespace AlgorithmsLab4.Tests;

public sealed class SortRunnerTests
{
    public static TheoryData<SortAlgorithm> Algorithms =>
    [
        SortAlgorithm.SelectSort,
        SortAlgorithm.BubbleSort,
        SortAlgorithm.HeapSort,
        SortAlgorithm.QuickSort,
    ];

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void Sort_ProducesAscendingArray_ForRandomData(SortAlgorithm algorithm)
    {
        var random = new Random(42);

        for (var iteration = 0; iteration < 80; iteration++)
        {
            var size = random.Next(0, 101);
            var values = new int[size];
            for (var index = 0; index < size; index++)
            {
                values[index] = random.Next(0, 30);
            }

            var expected = (int[])values.Clone();
            Array.Sort(expected);

            var events = SortRunner.Run(algorithm, values).ToList();

            Assert.Equal(expected, values);
            Assert.All(events, sortEvent =>
            {
                Assert.Equal(values.Length, sortEvent.Values.Length);
                Assert.False(string.IsNullOrWhiteSpace(sortEvent.Explanation));
            });
        }
    }

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void Sort_LogsEveryComparisonAndSwap(SortAlgorithm algorithm)
    {
        var values = new[] { 5, 1, 4, 2, 8 };
        var events = SortRunner.Run(algorithm, values).ToList();

        foreach (var sortEvent in events.Where(sortEvent =>
                     sortEvent.Kind is SortEventKind.Compare or SortEventKind.Swap))
        {
            Assert.False(string.IsNullOrWhiteSpace(sortEvent.LogText));
        }

        Assert.Equal(new[] { 1, 2, 4, 5, 8 }, values);
    }

    [Fact]
    public void HeapSort_AddsTreeNodesOneByOneBeforeSorting()
    {
        var source = new[] { 5, 1, 4, 2, 8 };
        var values = (int[])source.Clone();
        var events = SortRunner.Run(SortAlgorithm.HeapSort, values).ToList();

        var nodeEvents = events.TakeWhile(sortEvent => sortEvent.Kind == SortEventKind.NodeAdded).ToList();
        Assert.Equal(source.Length, nodeEvents.Count);

        for (var index = 0; index < nodeEvents.Count; index++)
        {
            Assert.Equal(index, nodeEvents[index].IndexA);
            Assert.Equal(source[index], nodeEvents[index].ValueA);
            Assert.Equal(source, nodeEvents[index].Values);
        }

        Assert.DoesNotContain(
            events.Skip(nodeEvents.Count),
            sortEvent => sortEvent.Kind == SortEventKind.NodeAdded);
    }

    [Fact]
    public void QuickSort_MarksElementOnlyWhenItReachesFinalPosition()
    {
        var random = new Random(7);

        for (var iteration = 0; iteration < 120; iteration++)
        {
            var size = random.Next(1, 60);
            var source = new int[size];
            for (var index = 0; index < size; index++)
            {
                source[index] = random.Next(0, 20);
            }

            var expected = (int[])source.Clone();
            Array.Sort(expected);

            var values = (int[])source.Clone();
            var events = SortRunner.Run(SortAlgorithm.QuickSort, values).ToList();
            var marked = new HashSet<int>();

            foreach (var sortEvent in events.Where(sortEvent => sortEvent.Kind == SortEventKind.MarkSorted))
            {
                Assert.Equal(expected[sortEvent.SortedIndex], sortEvent.ValueA);
                Assert.True(
                    marked.Add(sortEvent.SortedIndex),
                    $"Индекс {sortEvent.SortedIndex} отмечен отсортированным повторно.");
            }

            Assert.Equal(source.Length, marked.Count);
            Assert.Equal(expected, values);
        }
    }
}
