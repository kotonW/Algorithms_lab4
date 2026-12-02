namespace AlgorithmsLab4.Core.ExternalSort;

/// <summary>
/// Внешняя сортировка CSV-таблицы методом слияния. Входной файл читается
/// потоково, промежуточные серии хранятся во временных файлах, а результат
/// записывается в отдельный CSV-файл с тем же набором колонок.
/// </summary>
public static class ExternalSorter
{
    /// <summary>
    /// Выполняет сортировку и возвращает шаги для пошаговой визуализации.
    /// Итоговая информация находится в последнем шаге (<see cref="ExternalSortStep.Result"/>).
    /// </summary>
    public static IEnumerable<ExternalSortStep> Sort(
        string inputPath,
        string outputPath,
        ExternalSortOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(options);

        if (!File.Exists(inputPath))
        {
            throw new FileNotFoundException("Входной CSV-файл не найден.", inputPath);
        }

        if (string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Итоговый файл должен отличаться от входного.", nameof(outputPath));
        }

        if (options.RunSize < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Размер блока должен быть положительным.");
        }

        var delimiter = CsvTable.DetectDelimiter(inputPath);
        string[] headers;
        using (var headerReader = new CsvRecordReader(inputPath, delimiter))
        {
            headers = headerReader.Headers;
        }

        if (headers.Length == 0)
        {
            throw new InvalidDataException("В файле нет заголовка таблицы.");
        }

        if (options.KeyColumnIndex < 0 || options.KeyColumnIndex >= headers.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Ключевая колонка отсутствует в таблице.");
        }

        if (options.FilterColumnIndex >= headers.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Колонка фильтра отсутствует в таблице.");
        }

        var numeric = IsNumericKey(inputPath, delimiter, options.KeyColumnIndex);
        var comparer = new ExternalRecordComparer(
            options.KeyColumnIndex,
            options.KeyColumnName,
            numeric,
            options.Descending);
        var tempRoot = string.IsNullOrWhiteSpace(options.TempDirectoryRoot)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AlgorithmsLab4",
                "temp")
            : options.TempDirectoryRoot;
        var tempDirectory = Path.Combine(tempRoot, $"external_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);

        var context = new SortContext(headers, options, delimiter, comparer, tempDirectory);

        try
        {
            yield return Info(
                context,
                $"Читаем файл «{Path.GetFileName(inputPath)}»: {headers.Length} колонок, разделитель «{DescribeDelimiter(delimiter)}».",
                $"Тип ключа: {(numeric ? "число" : "строка")}. Направление: {(options.Descending ? "по убыванию" : "по возрастанию")}.");

            if (options.Method == ExternalSortMethod.NaturalMerge)
            {
                foreach (var step in CreateNaturalRuns(inputPath, context))
                {
                    yield return step;
                }
            }
            else
            {
                foreach (var step in CreateFixedRuns(inputPath, context))
                {
                    yield return step;
                }
            }

            if (context.RecordsSelected == 0)
            {
                WriteEmptyOutput(outputPath, headers, delimiter);
                yield return new ExternalSortStep
                {
                    Kind = ExternalSortStepKind.Completed,
                    Title = "Подходящих записей нет — создан пустой файл с заголовком.",
                    LogText = $"Результат: {outputPath}",
                    Result = context.CreateResult(outputPath),
                };
                yield break;
            }

            var fanIn = options.Method == ExternalSortMethod.MultiwayMerge
                ? Math.Clamp(options.FanIn, 2, 8)
                : 2;

            while (context.Runs.Count > 1)
            {
                context.MergePasses++;
                var currentRuns = context.Runs.ToArray();
                var nextRuns = new List<string>();
                var pass = context.MergePasses;

                yield return Info(
                    context,
                    $"Проход слияния {pass}: объединяем {currentRuns.Length} серий по {fanIn} за раз.",
                    $"Серий до прохода: {currentRuns.Length}.");

                for (var start = 0; start < currentRuns.Length; start += fanIn)
                {
                    var group = currentRuns.Skip(start).Take(fanIn).ToArray();
                    if (group.Length == 1)
                    {
                        nextRuns.Add(group[0]);
                        continue;
                    }

                    var targetPath = Path.Combine(tempDirectory, $"merge_{pass}_{nextRuns.Count + 1:D3}.csv");
                    yield return new ExternalSortStep
                    {
                        Kind = ExternalSortStepKind.MergePass,
                        Title = $"Сливаем {group.Length} серии в один файл.",
                        LogText = $"Слияние серий: {string.Join(" + ", group.Select(Path.GetFileName))} → {Path.GetFileName(targetPath)}",
                        Frame = new ExternalSortFrame(
                            new ExternalSortLane("Входные серии", group.Select(path => Path.GetFileName(path)).ToArray()),
                            new ExternalSortLane("Выходная серия", [Path.GetFileName(targetPath)])),
                        Comparisons = comparer.Comparisons,
                        Moves = context.Moves,
                        RunsCreated = context.RunsCreated,
                        MergePasses = pass,
                    };

                    foreach (var step in MergeGroup(group, targetPath, context))
                    {
                        yield return step;
                    }

                    nextRuns.Add(targetPath);
                }

                context.Runs.Clear();
                context.Runs.AddRange(nextRuns);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath)) ?? ".");
            File.Copy(context.Runs[0], outputPath, overwrite: true);

            var result = context.CreateResult(outputPath);
            yield return new ExternalSortStep
            {
                Kind = ExternalSortStepKind.Completed,
                Title = $"Готово! Отсортировано записей: {result.RecordCount}.",
                LogText = $"Результат сохранён: {outputPath}",
                Comparisons = result.Comparisons,
                Moves = result.Moves,
                RunsCreated = result.RunsCreated,
                MergePasses = result.MergePasses,
                Result = result,
            };
        }
        finally
        {
            TryDeleteDirectory(tempDirectory);
        }
    }

    private static IEnumerable<ExternalSortStep> CreateFixedRuns(string inputPath, SortContext context)
    {
        using var reader = new CsvRecordReader(inputPath, context.Delimiter);
        var buffer = new List<CsvRecord>(context.Options.RunSize);

        while (true)
        {
            buffer.Clear();
            while (buffer.Count < context.Options.RunSize)
            {
                var row = reader.Read();
                if (row == null)
                {
                    break;
                }

                var record = new CsvRecord(row);
                if (!context.MatchesFilter(record))
                {
                    context.FilteredOut++;
                    continue;
                }

                context.RecordsSelected++;
                buffer.Add(record);
            }

            if (buffer.Count == 0)
            {
                break;
            }

            context.RunsCreated++;
            var runNumber = context.RunsCreated;
            yield return Info(
                context,
                $"Блок {runNumber}: прочитано {buffer.Count} записей. Сортируем блок в памяти.",
                $"Размер блока — {context.Options.RunSize} записей.",
                new ExternalSortFrame(Preview("Блок в памяти", buffer, context)));

            foreach (var step in SortChunk(buffer, context))
            {
                yield return step;
            }

            var runPath = Path.Combine(context.TempDirectory, $"run_{runNumber:D3}.csv");
            WriteRun(runPath, buffer, context);
            context.Runs.Add(runPath);

            yield return new ExternalSortStep
            {
                Kind = ExternalSortStepKind.RunCreated,
                Title = $"Серия {runNumber} записана во временный файл.",
                LogText = $"Серия {runNumber}: {buffer.Count} записей → {Path.GetFileName(runPath)}",
                Frame = new ExternalSortFrame(Preview(Path.GetFileName(runPath), buffer, context)),
                Comparisons = context.Comparer.Comparisons,
                Moves = context.Moves,
                RunsCreated = context.RunsCreated,
                MergePasses = context.MergePasses,
            };

            if (buffer.Count < context.Options.RunSize)
            {
                break;
            }
        }
    }

    private static IEnumerable<ExternalSortStep> CreateNaturalRuns(string inputPath, SortContext context)
    {
        using var reader = new CsvRecordReader(inputPath, context.Delimiter);
        var currentRun = new List<CsvRecord>();

        while (true)
        {
            CsvRecord? record = null;
            while (reader.Read() is { } row)
            {
                var candidate = new CsvRecord(row);
                if (!context.MatchesFilter(candidate))
                {
                    context.FilteredOut++;
                    continue;
                }

                context.RecordsSelected++;
                record = candidate;
                break;
            }

            if (record == null)
            {
                break;
            }

            if (currentRun.Count > 0)
            {
                var comparison = context.Comparer.Compare(currentRun[^1], record);
                yield return ComparisonStep(context, currentRun[^1], record, comparison,
                    new ExternalSortFrame(
                        new ExternalSortLane($"Текущая серия · {currentRun.Count} записей",
                            [context.Comparer.KeyOf(currentRun[^1])], 0),
                        new ExternalSortLane(comparison <= 0 ? "Добавим в серию" : "Начнём новую серию",
                            [context.Comparer.KeyOf(record)], 0)));

                if (comparison > 0)
                {
                    foreach (var step in FlushNaturalRun(currentRun, context))
                    {
                        yield return step;
                    }

                    currentRun.Clear();
                }
            }

            currentRun.Add(record);
        }

        if (currentRun.Count > 0)
        {
            foreach (var step in FlushNaturalRun(currentRun, context))
            {
                yield return step;
            }
        }
    }

    private static IEnumerable<ExternalSortStep> FlushNaturalRun(List<CsvRecord> records, SortContext context)
    {
        context.RunsCreated++;
        var runNumber = context.RunsCreated;
        var runPath = Path.Combine(context.TempDirectory, $"natural_{runNumber:D3}.csv");
        WriteRun(runPath, records, context);
        context.Runs.Add(runPath);

        yield return new ExternalSortStep
        {
            Kind = ExternalSortStepKind.RunCreated,
            Title = $"Найдена естественная серия {runNumber}: {records.Count} записей.",
            LogText = $"Естественная серия {runNumber}: {records.Count} записей → {Path.GetFileName(runPath)}",
            Frame = new ExternalSortFrame(Preview(Path.GetFileName(runPath), records, context)),
            Comparisons = context.Comparer.Comparisons,
            Moves = context.Moves,
            RunsCreated = context.RunsCreated,
            MergePasses = context.MergePasses,
        };
    }

    /// <summary>
    /// Сортировка блока слиянием. В отличие от сортировки вставками, здесь
    /// в каждый момент сравниваются только две записи — левая и правая, —
    /// поэтому в рабочей памяти алгоритма находятся ровно два значения.
    /// Временный буфер нужен лишь для уже слитого отрезка.
    /// </summary>
    private static IEnumerable<ExternalSortStep> SortChunk(List<CsvRecord> records, SortContext context)
    {
        var count = records.Count;
        if (count < 2)
        {
            yield break;
        }

        yield return Info(
            context,
            $"Блок из {count} записей сортируем слиянием.",
            "Сортировка вставками больше не используется: на каждом шаге сравниваются ровно две записи — левая и правая.");

        var buffer = new CsvRecord[count];

        for (var width = 1; width < count; width *= 2)
        {
            yield return Info(
                context,
                $"Проход слияния: соседние серии по {width} записей.",
                $"Ширина серии на этом проходе — {width}. Серии сливаются попарно.");

            for (var start = 0; start < count; start += width * 2)
            {
                var middle = Math.Min(start + width, count);
                var end = Math.Min(start + width * 2, count);

                // Второй серии нет: остаток уже упорядочен и переходит
                // в следующий проход без изменений.
                if (middle >= end)
                {
                    continue;
                }

                var left = start;
                var right = middle;
                var target = start;

                while (left < middle && right < end)
                {
                    var leftRecord = records[left];
                    var rightRecord = records[right];
                    var comparison = context.Comparer.Compare(leftRecord, rightRecord);

                    yield return ComparisonStep(
                        context,
                        leftRecord,
                        rightRecord,
                        comparison,
                        new ExternalSortFrame(
                            Preview("Блок в памяти", records, context, -1, left, right),
                            new ExternalSortLane(
                                $"Левая запись · позиция {left}",
                                [context.DescribeFull(leftRecord)],
                                0),
                            new ExternalSortLane(
                                $"Правая запись · позиция {right}",
                                [context.DescribeFull(rightRecord)],
                                0)));

                    var takeLeft = comparison <= 0;
                    var chosen = takeLeft ? leftRecord : rightRecord;
                    var chosenFrom = takeLeft ? left : right;

                    buffer[target] = chosen;
                    if (takeLeft)
                    {
                        left++;
                    }
                    else
                    {
                        right++;
                    }

                    target++;
                    context.Moves++;

                    yield return MoveStep(
                        context,
                        $"Переносим {context.Comparer.Describe(chosen)} в буфер на позицию {target - 1}.",
                        $"Запись в буфер: {context.DescribeFull(chosen)} → временная позиция {target - 1} (взята из позиции {chosenFrom}).",
                        new ExternalSortFrame(
                            Preview("Блок в памяти", records, context, -1, chosenFrom),
                            new ExternalSortLane(
                                $"Буфер · записано {target - start} из {end - start}",
                                buffer.Skip(start).Take(target - start).Select(context.Comparer.KeyOf).ToArray())));
                }

                // Остаток одной из серий дописываем без сравнений: он уже упорядочен.
                var remainingStart = target;
                if (left < middle)
                {
                    for (var index = left; index < middle; index++)
                    {
                        buffer[target++] = records[index];
                    }
                }
                else
                {
                    for (var index = right; index < end; index++)
                    {
                        buffer[target++] = records[index];
                    }
                }

                if (target > remainingStart)
                {
                    context.Moves += target - remainingStart;
                    yield return MoveStep(
                        context,
                        $"Дописываем остаток серии без сравнений: {target - remainingStart} записей.",
                        $"В буфер дописано {target - remainingStart} записей с позиции {remainingStart}.",
                        new ExternalSortFrame(Preview("Блок в памяти", records, context, -1, remainingStart)));
                }

                // Возвращаем слитый отрезок в блок, чтобы следующий шаг видел
                // уже готовый порядок.
                for (var index = start; index < end; index++)
                {
                    records[index] = buffer[index];
                }

                yield return Info(
                    context,
                    $"Серии [{start}..{middle - 1}] и [{middle}..{end - 1}] слиты.",
                    $"Отрезок {start}–{end - 1} теперь упорядочен.",
                    new ExternalSortFrame(Preview("Блок в памяти", records, context, -1, start)));
            }
        }
    }

    private static IEnumerable<ExternalSortStep> MergeGroup(
        IReadOnlyList<string> runPaths,
        string targetPath,
        SortContext context)
    {
        var readers = new List<CsvRecordReader>();
        try
        {
            foreach (var runPath in runPaths)
            {
                readers.Add(new CsvRecordReader(runPath, context.Delimiter));
            }

            using var writer = new CsvRecordWriter(targetPath, context.Delimiter);
            writer.WriteHeader(context.Headers);

            var heads = new CsvRecord?[readers.Count];
            for (var index = 0; index < readers.Count; index++)
            {
                heads[index] = readers[index].Read() is { } row ? new CsvRecord(row) : null;
            }

            const int outputPreviewSize = 8;
            var writtenKeys = new Queue<string>(outputPreviewSize);
            var writtenCount = 0;
            var fileNames = runPaths.Select(path => Path.GetFileName(path)).ToArray();
            var outputName = Path.GetFileName(targetPath);

            ExternalSortFrame ShowMerge(params int[] highlighted)
            {
                var lanes = new ExternalSortLane[heads.Length + 1];
                for (var index = 0; index < heads.Length; index++)
                {
                    lanes[index] = new ExternalSortLane(fileNames[index],
                        [heads[index] is { } head ? context.Comparer.KeyOf(head) : "Серия исчерпана"],
                        highlighted.Contains(index) ? [0] : []);
                }

                lanes[^1] = new ExternalSortLane(
                    $"{outputName} · записано {writtenCount} · последние {writtenKeys.Count}",
                    writtenKeys.ToArray());
                return new ExternalSortFrame(lanes);
            }

            while (true)
            {
                var best = -1;
                for (var index = 0; index < heads.Length; index++)
                {
                    if (heads[index] is not { } candidate)
                    {
                        continue;
                    }

                    if (best < 0)
                    {
                        best = index;
                        continue;
                    }

                    var comparison = context.Comparer.Compare(candidate, heads[best]!);
                    yield return ComparisonStep(context, candidate, heads[best]!, comparison, ShowMerge(index, best));

                    if (comparison < 0)
                    {
                        best = index;
                    }
                }

                if (best < 0)
                {
                    break;
                }

                var selected = heads[best]!;
                writer.WriteRecord(selected.Fields);
                context.Moves++;
                writtenCount++;
                if (writtenKeys.Count == outputPreviewSize)
                {
                    writtenKeys.Dequeue();
                }

                writtenKeys.Enqueue(context.Comparer.KeyOf(selected));
                yield return MoveStep(
                    context,
                    $"Записываем {context.Comparer.Describe(selected)} в «{Path.GetFileName(targetPath)}».",
                    $"Запись в файл «{Path.GetFileName(targetPath)}»: {context.Comparer.Describe(selected)}",
                    ShowMerge(best));

                heads[best] = readers[best].Read() is { } next ? new CsvRecord(next) : null;
            }
        }
        finally
        {
            foreach (var reader in readers)
            {
                reader.Dispose();
            }
        }
    }

    private static void WriteRun(string path, IReadOnlyList<CsvRecord> records, SortContext context)
    {
        using var writer = new CsvRecordWriter(path, context.Delimiter);
        writer.WriteHeader(context.Headers);
        foreach (var record in records)
        {
            writer.WriteRecord(record.Fields);
        }

        context.Moves += records.Count;
    }

    private static void WriteEmptyOutput(string outputPath, IReadOnlyList<string> headers, char delimiter)
    {
        using var writer = new CsvRecordWriter(outputPath, delimiter);
        writer.WriteHeader(headers);
    }

    private static bool IsNumericKey(string inputPath, char delimiter, int keyIndex)
    {
        using var reader = new CsvRecordReader(inputPath, delimiter);
        var hasValue = false;

        while (reader.Read() is { } row)
        {
            if (keyIndex >= row.Length)
            {
                return false;
            }

            var value = row[keyIndex];
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            hasValue = true;
            if (!ExternalRecordComparer.IsNumericValue(value))
            {
                return false;
            }
        }

        return hasValue;
    }

    private static ExternalSortLane Preview(
        string title, IReadOnlyList<CsvRecord> records, SortContext context, int gap = -1, params int[] highlighted)
    {
        const int previewSize = 32;
        var start = Math.Clamp(highlighted.FirstOrDefault() - previewSize / 2, 0,
            Math.Max(0, records.Count - previewSize));
        var keys = records.Skip(start).Take(previewSize)
            .Select((record, index) => start + index == gap ? "·" : context.Comparer.KeyOf(record)).ToArray();
        return new ExternalSortLane($"{title} · {start + 1}–{start + keys.Length} из {records.Count}",
            keys, highlighted.Select(index => index - start).ToArray());
    }

    private static ExternalSortStep Info(
        SortContext context, string title, string logText, ExternalSortFrame? frame = null)
        => new()
        {
            Kind = ExternalSortStepKind.Info,
            Title = title,
            LogText = logText,
            Frame = frame,
            Comparisons = context.Comparer.Comparisons,
            Moves = context.Moves,
            RunsCreated = context.RunsCreated,
            MergePasses = context.MergePasses,
        };

    private static ExternalSortStep ComparisonStep(
        SortContext context,
        CsvRecord left,
        CsvRecord right,
        int comparison,
        ExternalSortFrame frame)
    {
        var raw = context.Comparer.CompareKeys(left, right);
        var relation = raw < 0 ? "<" : raw > 0 ? ">" : "=";
        var direction = context.Options.Descending ? "убывание" : "возрастание";
        var decision = comparison switch
        {
            < 0 => "левая запись идёт раньше",
            > 0 => "правая запись идёт раньше",
            _ => "ключи равны",
        };

        return new ExternalSortStep
        {
            Kind = ExternalSortStepKind.Comparison,
            Title = "Сравниваем две записи.",
            Frame = frame,
            LogText = $"Сравнение ({direction}): {context.DescribeFull(left)} {relation} {context.DescribeFull(right)} → {decision}",
            Comparisons = context.Comparer.Comparisons,
            Moves = context.Moves,
            RunsCreated = context.RunsCreated,
            MergePasses = context.MergePasses,
        };
    }

    private static ExternalSortStep MoveStep(
        SortContext context, string title, string logText, ExternalSortFrame frame)
        => new()
        {
            Kind = ExternalSortStepKind.Move,
            Title = title,
            LogText = logText,
            Frame = frame,
            Comparisons = context.Comparer.Comparisons,
            Moves = context.Moves,
            RunsCreated = context.RunsCreated,
            MergePasses = context.MergePasses,
        };

    private static string DescribeDelimiter(char delimiter)
        => delimiter switch
        {
            '\t' => "табуляция",
            ';' => "точка с запятой",
            ',' => "запятая",
            _ => delimiter.ToString(),
        };

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Временные файлы не критичны: операционная система очистит их позже.
        }
        catch (UnauthorizedAccessException)
        {
            // См. комментарий выше.
        }
    }

    private sealed class SortContext(
        string[] headers,
        ExternalSortOptions options,
        char delimiter,
        ExternalRecordComparer comparer,
        string tempDirectory)
    {
        public string[] Headers { get; } = headers;

        public ExternalSortOptions Options { get; } = options;

        public char Delimiter { get; } = delimiter;

        public ExternalRecordComparer Comparer { get; } = comparer;

        public string TempDirectory { get; } = tempDirectory;

        public List<string> Runs { get; } = [];

        public long Moves { get; set; }

        public int RecordsSelected { get; set; }

        public int FilteredOut { get; set; }

        public int RunsCreated { get; set; }

        public int MergePasses { get; set; }

        public bool MatchesFilter(CsvRecord record)
        {
            if (Options.FilterColumnIndex < 0 || string.IsNullOrWhiteSpace(Options.FilterValue))
            {
                return true;
            }

            if (Options.FilterColumnIndex >= record.Fields.Length)
            {
                return false;
            }

            return string.Equals(
                record.Fields[Options.FilterColumnIndex].Trim(),
                Options.FilterValue.Trim(),
                StringComparison.CurrentCultureIgnoreCase);
        }

        /// <summary>
        /// Полное описание записи: все колонки вместе с заголовками. Нужно, чтобы
        /// в журнале было видно не только ключевое поле, но и всё состояние
        /// сравниваемых записей.
        /// </summary>
        public string DescribeFull(CsvRecord record)
        {
            if (record.Fields.Length == 0)
            {
                return "«пустая запись»";
            }

            var parts = new string[record.Fields.Length];
            for (var index = 0; index < record.Fields.Length; index++)
            {
                var header = index < Headers.Length ? Headers[index] : $"Колонка {index + 1}";
                parts[index] = $"{header} = {record.Fields[index]}";
            }

            return string.Join("; ", parts);
        }

        public ExternalSortResult CreateResult(string outputPath)
            => new(
                outputPath,
                RecordsSelected,
                FilteredOut,
                Comparer.Comparisons,
                Moves,
                RunsCreated,
                MergePasses,
                Options.Method,
                Options.KeyColumnName,
                Options.Descending);
    }
}
