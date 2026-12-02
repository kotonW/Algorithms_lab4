using AlgorithmsLab4.Core.Words;

namespace AlgorithmsLab4.Tests;

public sealed class WordSorterTests
{
    [Fact]
    public void QuickAndRadixSort_ProduceSameLexicographicOrder()
    {
        var words = TextCorpus.CreateWords(5000, seed: 17);

        var quick = (string[])words.Clone();
        QuickSorter.Sort(quick);

        var radix = (string[])words.Clone();
        RadixSorter.Sort(radix);

        var expected = (string[])words.Clone();
        Array.Sort(expected, StringComparer.Ordinal);

        Assert.Equal(expected, quick);
        Assert.Equal(expected, radix);

        for (var index = 1; index < quick.Length; index++)
        {
            Assert.True(string.CompareOrdinal(quick[index - 1], quick[index]) <= 0);
        }
    }

    [Fact]
    public void QuickSortTrace_ReportsActualPartitionAndInsertionRanges()
    {
        var words = Enumerable.Range(1, 24).Reverse().Select(number => $"{number:D2}").ToArray();
        var expected = words.Order(StringComparer.Ordinal).ToArray();
        var partitions = 0;
        var insertions = 0;

        QuickSorter.Sort(words, step =>
        {
            if (step.Pivot is { } pivot)
            {
                partitions++;
                Assert.All(words[step.Low..step.LessEnd], word => Assert.True(string.CompareOrdinal(word, pivot) < 0));
                Assert.All(words[step.LessEnd..step.Next], word => Assert.Equal(pivot, word));
                Assert.All(words[(step.UnclassifiedEnd + 1)..(step.High + 1)],
                    word => Assert.True(string.CompareOrdinal(word, pivot) > 0));
            }
            else if (step.Current is { } current)
            {
                insertions++;
                Assert.Equal(current, words[step.LessEnd]);
                var prefix = words[step.Low..step.Next];
                Assert.Equal(prefix.Order(StringComparer.Ordinal), prefix);
            }
        });

        Assert.True(partitions > 0);
        Assert.True(insertions > 0);
        Assert.Equal(expected, words);
    }

    [Fact]
    public void RadixSortTrace_ReportsStableOrderAfterEachPosition()
    {
        string[] words = ["яма", "я", "кот", "котик", "кот", "c"];
        var expected = (string[])words.Clone();
        var positions = new List<int>();

        RadixSorter.Sort(words, (position, sorted) =>
        {
            positions.Add(position);
            expected = expected.OrderBy(word => position < word.Length ? word[position] : '\0').ToArray();
            Assert.Equal(expected, sorted);
        });

        Assert.Equal([4, 3, 2, 1, 0], positions);
        Assert.Equal(expected, words);
    }

    [Fact]
    public void Tokenizer_IgnoresPunctuationAndNormalizesCase()
    {
        var words = WordTokenizer.Tokenize("Don't stop! The FOX, the dog... and the fox.");

        Assert.Equal(["don't", "stop", "the", "fox", "the", "dog", "and", "the", "fox"], words);
    }

    [Fact]
    public void CountSorted_CountsAdjacentDuplicates()
    {
        string[] words = ["apple", "apple", "banana", "cherry", "cherry", "cherry"];

        var counts = WordAnalyzer.CountSorted(words);

        Assert.Equal(
            [new WordCount("apple", 2), new WordCount("banana", 1), new WordCount("cherry", 3)],
            counts);
    }

    [Fact]
    public void Analyze_ReturnsMatchingResultsAndCountsEveryWord()
    {
        var analysis = WordAnalyzer.Analyze(TextCorpus.SampleText);

        Assert.True(analysis.ResultsMatch);
        Assert.Equal(analysis.Words.Length, analysis.QuickSorted.Length);
        Assert.Equal(analysis.Words.Length, analysis.QuickSorted.Length);
        Assert.Equal(analysis.QuickSorted.Length, analysis.Counts.Sum(count => count.Count));
        Assert.Equal(analysis.Words.Length, analysis.Counts.Sum(count => count.Count));
        Assert.True(analysis.QuickMilliseconds >= 0);
        Assert.True(analysis.RadixMilliseconds >= 0);
    }

    [Fact]
    public void Benchmark_ProducesMatchingResults()
    {
        var result = BenchmarkRunner.RunOne(1000, repetitions: 1);

        Assert.Equal(1000, result.WordCount);
        Assert.True(result.ResultsMatch);
        Assert.True(result.QuickMilliseconds >= 0);
        Assert.True(result.RadixMilliseconds >= 0);
        Assert.True(result.UniqueWords > 0);
    }
}
