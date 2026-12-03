namespace AlgorithmsLab4.Core.ExternalSort;

/// <summary>
/// Внешняя сортировка CSV-таблицы. Все три метода — прямое, естественное и
/// многопутевое слияние — работают только через слияние файлов: записи не
/// сортируются в оперативной памяти. В каждый момент сравниваются ровно две
/// записи, по одной из каждого из двух файлов; результат пишется потоком.
/// </summary>
/// <remarks>
/// Прямое слияние: серии длиной 1, 2, 4, … раскладываются по двум файлам и
/// попарно сливаются. Естественное: серии — это уже упорядоченные участки данных,
/// их границы находятся сравнением соседних записей. Многопутевое: серии
/// раскладываются по <c>FanIn</c> файлам, а сливаются цепочкой попарных слияний
/// (первый файл со вторым, результат с третьим и т. д.), поэтому одновременно
/// по-прежнему сравниваются только два файла.
/// </remarks>
public static class ExternalSorter
{
    private const int TrailSize = 8;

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

            var natural = options.Method == ExternalSortMethod.NaturalMerge;
            var fanIn = options.Method == ExternalSortMethod.MultiwayMerge
                ? Math.Clamp(options.FanIn, 2, 8)
                : 2;

            // Подготовка: потоково копируем нужные записи в рабочий файл.
            // Здесь нет ни сравнений, ни сортировки — только фильтр.
            var sourcePath = Path.Combine(tempDirectory, "source.csv");
            PrepareSource(inputPath, sourcePath, context);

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

            yield return Info(
                context,
                $"Рабочий файл «{Path.GetFileName(sourcePath)}» готов: {context.RecordsSelected} записей.",
                $"{DescribeMethod(options.Method, fanIn)} Отфильтровано записей: {context.FilteredOut}. " +
                "В оперативной памяти одновременно находятся только две сравниваемые записи.");

            var total = context.RecordsSelected;
            long width = 1;
            var pass = 0;

            while (natural || width < total)
            {
                pass++;
                context.Parts.Clear();
                context.RunsInPass = 0;

                if (natural)
                {
                    foreach (var step in DistributeNatural(sourcePath, pass, context))
                    {
                        yield return step;
                    }
                }
                else
                {
                    foreach (var step in DistributeByWidth(sourcePath, pass, width, fanIn, context))
                    {
                        yield return step;
                    }
                }

                if (context.RunsInPass <= 1)
                {
                    yield return Info(
                        context,
                        "Все записи образуют одну серию — файл уже отсортирован.",
                        "Остался один упорядоченный участок, дальнейшее слияние не нужно.");
                    break;
                }

                context.MergePasses++;
                var mergedPath = Path.Combine(tempDirectory, $"pass{pass}_merged.csv");
                foreach (var step in MergeParts(pass, width, natural, mergedPath, context))
                {
                    yield return step;
                }

                sourcePath = mergedPath;
                width *= fanIn;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath)) ?? ".");
            File.Copy(sourcePath, outputPath, overwrite: true);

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

    private static void PrepareSource(string inputPath, string sourcePath, SortContext context)
    {
        using var reader = new CsvRecordReader(inputPath, context.Delimiter);
        using var writer = new CsvRecordWriter(sourcePath, context.Delimiter);
        writer.WriteHeader(context.Headers);

        while (reader.Read() is { } row)
        {
            var record = new CsvRecord(row);
            if (!context.MatchesFilter(record))
            {
                context.FilteredOut++;
                continue;
            }

            context.RecordsSelected++;
            context.Moves++;
            writer.WriteRecord(row);
        }
    }

    /// <summary>
    /// Прямое и многопутевое слияние, фаза распределения: серии фиксированной
    /// ширины по очереди раскладываются по <paramref name="fanIn"/> файлам.
    /// Сравнений здесь нет — записи просто переписываются.
    /// </summary>
    private static IEnumerable<ExternalSortStep> DistributeByWidth(
        string sourcePath,
        int pass,
        long width,
        int fanIn,
        SortContext context)
    {
        var paths = new string[fanIn];
        var trails = new OutputTrail[fanIn];
        for (var index = 0; index < fanIn; index++)
        {
            paths[index] = Path.Combine(context.TempDirectory, $"pass{pass}_{(char)('B' + index)}.csv");
            trails[index] = new OutputTrail();
            context.Parts.Add(paths[index]);
        }

        yield return Info(
            context,
            $"Проход {pass}: раскладываем серии по {width} зап. в файлы {string.Join(", ", paths.Select(Path.GetFileName))}.",
            $"Проход {pass}, распределение. Серии по {width} записей по очереди переписываются из «{Path.GetFileName(sourcePath)}» " +
            $"в {fanIn} файла(ов). Сравнений нет.");

        using var reader = new CsvRecordReader(sourcePath, context.Delimiter);
        var writers = new CsvRecordWriter?[fanIn];
        try
        {
            for (var index = 0; index < fanIn; index++)
            {
                writers[index] = new CsvRecordWriter(paths[index], context.Delimiter);
                writers[index]!.WriteHeader(context.Headers);
            }

            var runIndex = 0;
            var finished = false;
            while (!finished)
            {
                var target = runIndex % fanIn;
                long copied = 0;

                while (copied < width)
                {
                    var row = reader.Read();
                    if (row == null)
                    {
                        finished = true;
                        break;
                    }

                    writers[target]!.WriteRecord(row);
                    trails[target].Add(context.Comparer.KeyOf(new CsvRecord(row)));
                    context.Moves++;
                    copied++;
                }

                if (copied == 0)
                {
                    break;
                }

                runIndex++;
                context.RunsInPass = runIndex;
                if (pass == 1)
                {
                    context.RunsCreated = runIndex;
                }

                yield return new ExternalSortStep
                {
                    Kind = ExternalSortStepKind.RunCreated,
                    Title = $"Серия {runIndex} ({copied} зап.) записана в «{Path.GetFileName(paths[target])}».",
                    LogText = $"Серия {runIndex}: {copied} записей → {Path.GetFileName(paths[target])}",
                    Frame = DistributionFrame(paths, trails, target),
                    Comparisons = context.Comparer.Comparisons,
                    Moves = context.Moves,
                    RunsCreated = context.RunsCreated,
                    MergePasses = context.MergePasses,
                };
            }
        }
        finally
        {
            foreach (var writer in writers)
            {
                writer?.Dispose();
            }
        }
    }

    /// <summary>
    /// Естественное слияние, фаза распределения: границы серий находятся
    /// сравнением соседних записей входного файла. В памяти — только предыдущая
    /// и текущая запись; серии по очереди уходят в два файла.
    /// </summary>
    private static IEnumerable<ExternalSortStep> DistributeNatural(
        string sourcePath,
        int pass,
        SortContext context)
    {
        string[] paths =
        [
            Path.Combine(context.TempDirectory, $"pass{pass}_B.csv"),
            Path.Combine(context.TempDirectory, $"pass{pass}_C.csv"),
        ];
        OutputTrail[] trails = [new OutputTrail(), new OutputTrail()];
        context.Parts.AddRange(paths);
        var sourceName = Path.GetFileName(sourcePath);

        yield return Info(
            context,
            $"Проход {pass}: ищем естественные серии в «{sourceName}».",
            $"Проход {pass}, распределение. Соседние записи сравниваются; пока порядок не нарушен, серия растёт, " +
            "затем начинается новая серия в другом файле (B/C по очереди).");

        using var reader = new CsvRecordReader(sourcePath, context.Delimiter);
        var writers = new CsvRecordWriter?[2];
        try
        {
            for (var index = 0; index < 2; index++)
            {
                writers[index] = new CsvRecordWriter(paths[index], context.Delimiter);
                writers[index]!.WriteHeader(context.Headers);
            }

            CsvRecord? previous = null;
            var target = 0;
            long runLength = 0;
            var runs = 0;

            while (reader.Read() is { } row)
            {
                var record = new CsvRecord(row);

                if (previous != null)
                {
                    var comparison = context.Comparer.Compare(previous, record);
                    yield return BoundaryStep(
                        context,
                        sourceName,
                        previous,
                        record,
                        comparison,
                        new ExternalSortFrame(
                            new ExternalSortLane(
                                $"Предыдущая запись · «{sourceName}»",
                                [context.Comparer.KeyOf(previous)],
                                0),
                            new ExternalSortLane(
                                comparison <= 0 ? "Следующая запись · остаётся в серии" : "Следующая запись · начнёт новую серию",
                                [context.Comparer.KeyOf(record)],
                                0)));

                    if (comparison > 0)
                    {
                        yield return NaturalRunClosed(context, paths, trails, target, runs, runLength);
                        target = 1 - target;
                        runLength = 0;
                    }
                }

                if (runLength == 0)
                {
                    runs++;
                    context.RunsInPass = runs;
                    if (pass == 1)
                    {
                        context.RunsCreated = runs;
                    }
                }

                writers[target]!.WriteRecord(row);
                trails[target].Add(context.Comparer.KeyOf(record));
                context.Moves++;
                runLength++;
                previous = record;
            }

            if (runLength > 0)
            {
                yield return NaturalRunClosed(context, paths, trails, target, runs, runLength);
            }
        }
        finally
        {
            foreach (var writer in writers)
            {
                writer?.Dispose();
            }
        }
    }

    private static ExternalSortStep NaturalRunClosed(
        SortContext context,
        string[] paths,
        OutputTrail[] trails,
        int target,
        int runNumber,
        long runLength)
        => new()
        {
            Kind = ExternalSortStepKind.RunCreated,
            Title = $"Естественная серия {runNumber}: {runLength} зап. → «{Path.GetFileName(paths[target])}».",
            LogText = $"Естественная серия {runNumber}: {runLength} записей → {Path.GetFileName(paths[target])}",
            Frame = DistributionFrame(paths, trails, target),
            Comparisons = context.Comparer.Comparisons,
            Moves = context.Moves,
            RunsCreated = context.RunsCreated,
            MergePasses = context.MergePasses,
        };

    private static ExternalSortFrame DistributionFrame(string[] paths, OutputTrail[] trails, int target)
    {
        var lanes = new ExternalSortLane[paths.Length];
        for (var index = 0; index < paths.Length; index++)
        {
            var keys = trails[index].Keys;
            lanes[index] = new ExternalSortLane(
                $"{Path.GetFileName(paths[index])} · записано {trails[index].Count} · последние {keys.Length}",
                keys,
                index == target && keys.Length > 0 ? [keys.Length - 1] : []);
        }

        return new ExternalSortFrame(lanes);
    }

    /// <summary>
    /// Фаза слияния. Из каждого файла берётся очередная серия; серии сливаются
    /// попарно. Для двух файлов это одно слияние, для большего числа — цепочка:
    /// (1-й + 2-й) → временный файл, (временный + 3-й) → … → итоговый файл прохода.
    /// </summary>
    private static IEnumerable<ExternalSortStep> MergeParts(
        int pass,
        long width,
        bool natural,
        string mergedPath,
        SortContext context)
    {
        var cursors = new List<RunCursor>();
        CsvRecordWriter? writer = null;
        try
        {
            foreach (var part in context.Parts)
            {
                cursors.Add(new RunCursor(part, context.Delimiter, context.Comparer.KeyOf, detectBoundaries: natural, isTemporary: false));
            }

            writer = new CsvRecordWriter(mergedPath, context.Delimiter);
            writer.WriteHeader(context.Headers);

            var trail = new OutputTrail();
            var outputName = Path.GetFileName(mergedPath);

            yield return Info(
                context,
                $"Проход слияния {context.MergePasses}: сливаем серии из {cursors.Count} файлов в «{outputName}».",
                natural
                    ? $"Проход слияния {context.MergePasses}: из B и C берётся по одной естественной серии, конец серии определяется сравнением со следующей записью."
                    : $"Проход слияния {context.MergePasses}: из каждого файла берётся серия по {width} записей; сравниваются только две записи за раз.");

            var group = 0;
            while (cursors.Any(cursor => cursor.Head != null))
            {
                group++;
                foreach (var cursor in cursors)
                {
                    cursor.StartRun(natural ? long.MaxValue : width);
                }

                var active = cursors.Where(cursor => cursor.HasRecord).ToList();
                if (active.Count == 1)
                {
                    foreach (var step in CopyRun(active[0], writer, trail, outputName, "Парной серии нет — переписываем без сравнений", context))
                    {
                        yield return step;
                    }

                    continue;
                }

                var accumulator = active[0];
                for (var index = 1; index < active.Count; index++)
                {
                    var right = active[index];
                    if (index == active.Count - 1)
                    {
                        foreach (var step in MergeTwo(accumulator, right, writer, trail, outputName, context))
                        {
                            yield return step;
                        }
                    }
                    else
                    {
                        var chainPath = Path.Combine(context.TempDirectory, $"pass{pass}_g{group:D3}_chain{index}.csv");
                        var chainTrail = new OutputTrail();
                        using (var chainWriter = new CsvRecordWriter(chainPath, context.Delimiter))
                        {
                            chainWriter.WriteHeader(context.Headers);
                            foreach (var step in MergeTwo(accumulator, right, chainWriter, chainTrail, Path.GetFileName(chainPath), context))
                            {
                                yield return step;
                            }
                        }

                        if (accumulator.IsTemporary)
                        {
                            accumulator.Dispose();
                        }

                        accumulator = new RunCursor(chainPath, context.Delimiter, context.Comparer.KeyOf, detectBoundaries: false, isTemporary: true);
                        accumulator.StartRun(long.MaxValue);
                    }
                }

                if (accumulator.IsTemporary)
                {
                    accumulator.Dispose();
                }
            }
        }
        finally
        {
            writer?.Dispose();
            foreach (var cursor in cursors)
            {
                cursor.Dispose();
            }
        }
    }

    /// <summary>
    /// Слияние двух серий. В памяти находятся ровно две записи — головы двух
    /// файлов. Каждое сравнение и каждая запись в результат — отдельный шаг.
    /// </summary>
    private static IEnumerable<ExternalSortStep> MergeTwo(
        RunCursor left,
        RunCursor right,
        CsvRecordWriter writer,
        OutputTrail trail,
        string outputName,
        SortContext context)
    {
        yield return new ExternalSortStep
        {
            Kind = ExternalSortStepKind.MergePass,
            Title = $"Сливаем «{left.Name}» и «{right.Name}» → «{outputName}».",
            LogText = $"Слияние серий: {left.Name} + {right.Name} → {outputName}",
            Frame = MergeFrame(left, right, trail, outputName, false, false, false),
            Comparisons = context.Comparer.Comparisons,
            Moves = context.Moves,
            RunsCreated = context.RunsCreated,
            MergePasses = context.MergePasses,
        };

        while (left.HasRecord && right.HasRecord)
        {
            var leftRecord = left.Head!;
            var rightRecord = right.Head!;
            var comparison = context.Comparer.Compare(leftRecord, rightRecord);

            yield return ComparisonStep(
                context,
                leftRecord,
                rightRecord,
                comparison,
                left.Name,
                right.Name,
                MergeFrame(left, right, trail, outputName, true, true, false));

            var takeLeft = comparison <= 0;
            var source = takeLeft ? left : right;
            var chosen = takeLeft ? leftRecord : rightRecord;

            writer.WriteRecord(chosen.Fields);
            context.Moves++;
            trail.Add(context.Comparer.KeyOf(chosen));

            yield return MoveStep(
                context,
                $"Записываем {context.Comparer.Describe(chosen)} в «{outputName}».",
                $"Запись из «{source.Name}» в «{outputName}»: {context.Comparer.Describe(chosen)}",
                MergeFrame(left, right, trail, outputName, takeLeft, !takeLeft, true));

            source.Advance();
            foreach (var step in CheckBoundary(source, chosen, context))
            {
                yield return step;
            }
        }

        // Одна из серий закончилась: остаток другой уже упорядочен.
        foreach (var cursor in new[] { left, right })
        {
            if (!cursor.HasRecord)
            {
                continue;
            }

            foreach (var step in CopyRun(cursor, writer, trail, outputName, "Дописываем остаток серии без сравнений", context))
            {
                yield return step;
            }
        }
    }

    /// <summary>Переписывает остаток серии из одного файла без сравнений между файлами.</summary>
    private static IEnumerable<ExternalSortStep> CopyRun(
        RunCursor cursor,
        CsvRecordWriter writer,
        OutputTrail trail,
        string outputName,
        string reason,
        SortContext context)
    {
        long count = 0;
        while (cursor.HasRecord)
        {
            var record = cursor.Head!;
            writer.WriteRecord(record.Fields);
            context.Moves++;
            trail.Add(context.Comparer.KeyOf(record));
            count++;

            cursor.Advance();
            foreach (var step in CheckBoundary(cursor, record, context))
            {
                yield return step;
            }
        }

        if (count > 0)
        {
            yield return MoveStep(
                context,
                $"{reason}: {count} зап. из «{cursor.Name}».",
                $"{reason}: {count} записей из «{cursor.Name}» → «{outputName}»",
                new ExternalSortFrame(
                    new ExternalSortLane(
                        $"{outputName} · записано {trail.Count} · последние {trail.Keys.Length}",
                        trail.Keys,
                        trail.Keys.Length > 0 ? [trail.Keys.Length - 1] : [])));
        }
    }

    /// <summary>
    /// Для естественного слияния: после чтения следующей записи файла сравниваем её
    /// с только что записанной, чтобы понять, закончилась ли серия.
    /// </summary>
    private static IEnumerable<ExternalSortStep> CheckBoundary(RunCursor cursor, CsvRecord taken, SortContext context)
    {
        if (!cursor.DetectsBoundaries || cursor.Head is not { } next)
        {
            yield break;
        }

        var comparison = context.Comparer.Compare(taken, next);
        yield return BoundaryStep(
            context,
            cursor.Name,
            taken,
            next,
            comparison,
            new ExternalSortFrame(
                new ExternalSortLane($"Только что записана · «{cursor.Name}»", [context.Comparer.KeyOf(taken)], 0),
                new ExternalSortLane(
                    comparison <= 0 ? "Следующая в файле · серия продолжается" : "Следующая в файле · серия закончилась",
                    [context.Comparer.KeyOf(next)],
                    0)));

        if (comparison > 0)
        {
            cursor.RunEnded = true;
        }
    }

    private static ExternalSortFrame MergeFrame(
        RunCursor left,
        RunCursor right,
        OutputTrail trail,
        string outputName,
        bool highlightLeft,
        bool highlightRight,
        bool highlightOutput)
    {
        var keys = trail.Keys;
        return new ExternalSortFrame(
            HeadLane(left, highlightLeft),
            HeadLane(right, highlightRight),
            new ExternalSortLane(
                $"{outputName} · записано {trail.Count} · последние {keys.Length}",
                keys,
                highlightOutput && keys.Length > 0 ? [keys.Length - 1] : []));

        ExternalSortLane HeadLane(RunCursor cursor, bool highlight)
            => new(
                $"{cursor.Name} · в памяти 1 запись",
                [cursor.HasRecord ? cursor.KeyText : "серия исчерпана"],
                highlight && cursor.HasRecord ? [0] : []);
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

    private static string DescribeMethod(ExternalSortMethod method, int fanIn)
        => method switch
        {
            ExternalSortMethod.NaturalMerge =>
                "Естественное слияние: серии — уже упорядоченные участки файла, сливаются попарно из двух файлов.",
            ExternalSortMethod.MultiwayMerge =>
                $"Многопутевое слияние: серии раскладываются по {fanIn} файлам и сливаются цепочкой попарных слияний.",
            _ =>
                "Прямое слияние: серии длиной 1, 2, 4, … раскладываются по двум файлам и попарно сливаются.",
        };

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

    /// <summary>Сравнение двух записей из двух файлов при слиянии.</summary>
    private static ExternalSortStep ComparisonStep(
        SortContext context,
        CsvRecord left,
        CsvRecord right,
        int comparison,
        string leftName,
        string rightName,
        ExternalSortFrame frame)
    {
        var raw = context.Comparer.CompareKeys(left, right);
        var relation = raw < 0 ? "<" : raw > 0 ? ">" : "=";
        var direction = context.Options.Descending ? "убывание" : "возрастание";
        var decision = comparison switch
        {
            < 0 => $"первой идёт запись из «{leftName}»",
            > 0 => $"первой идёт запись из «{rightName}»",
            _ => $"ключи равны — берём запись из «{leftName}» (порядок сохраняется)",
        };

        return new ExternalSortStep
        {
            Kind = ExternalSortStepKind.Comparison,
            Title = $"Сравниваем головы файлов «{leftName}» и «{rightName}».",
            Frame = frame,
            LogText = $"Сравнение ({direction}): «{leftName}»: {context.DescribeFull(left)} {relation} «{rightName}»: {context.DescribeFull(right)} → {decision}",
            Comparisons = context.Comparer.Comparisons,
            Moves = context.Moves,
            RunsCreated = context.RunsCreated,
            MergePasses = context.MergePasses,
        };
    }

    /// <summary>Сравнение соседних записей одного файла: продолжается серия или началась новая.</summary>
    private static ExternalSortStep BoundaryStep(
        SortContext context,
        string fileName,
        CsvRecord previous,
        CsvRecord next,
        int comparison,
        ExternalSortFrame frame)
    {
        var raw = context.Comparer.CompareKeys(previous, next);
        var relation = raw < 0 ? "<" : raw > 0 ? ">" : "=";
        var continues = comparison <= 0;

        return new ExternalSortStep
        {
            Kind = ExternalSortStepKind.Comparison,
            Title = continues
                ? $"Серия в «{fileName}» продолжается."
                : $"Серия в «{fileName}» закончилась.",
            Frame = frame,
            LogText = $"Проверка границы серии в «{fileName}»: {context.DescribeFull(previous)} {relation} {context.DescribeFull(next)} → "
                + (continues ? "порядок не нарушен, серия продолжается" : "порядок нарушен, дальше начинается новая серия"),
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

    /// <summary>Последние записанные в файл ключи — для показа «хвоста» файла в кадре.</summary>
    private sealed class OutputTrail
    {
        private readonly Queue<string> _keys = new(TrailSize);

        public int Count { get; private set; }

        public string[] Keys => _keys.ToArray();

        public void Add(string key)
        {
            if (_keys.Count == TrailSize)
            {
                _keys.Dequeue();
            }

            _keys.Enqueue(key);
            Count++;
        }
    }

    /// <summary>
    /// Потоковый «курсор» по файлу серий. Хранит ровно одну запись — голову файла.
    /// Серия ограничена шириной (прямое/многопутевое слияние) либо концом
    /// естественной серии (естественное слияние).
    /// </summary>
    private sealed class RunCursor : IDisposable
    {
        private readonly CsvRecordReader _reader;
        private readonly Func<CsvRecord, string> _keyOf;
        private long _limit = long.MaxValue;
        private long _taken;

        public RunCursor(string path, char delimiter, Func<CsvRecord, string> keyOf, bool detectBoundaries, bool isTemporary)
        {
            _keyOf = keyOf;
            Name = Path.GetFileName(path);
            DetectsBoundaries = detectBoundaries;
            IsTemporary = isTemporary;
            _reader = new CsvRecordReader(path, delimiter);
            Head = ReadNext();
        }

        public string Name { get; }

        public bool DetectsBoundaries { get; }

        public bool IsTemporary { get; }

        public CsvRecord? Head { get; private set; }

        public bool RunEnded { get; set; }

        public bool HasRecord => Head != null && !RunEnded && _taken < _limit;

        public string KeyText => Head is null ? string.Empty : _keyOf(Head);

        public void StartRun(long limit)
        {
            _limit = limit;
            _taken = 0;
            RunEnded = false;
        }

        /// <summary>Переходит к следующей записи файла (текущая голова уже обработана).</summary>
        public void Advance()
        {
            Head = ReadNext();
            _taken++;
        }

        public void Dispose() => _reader.Dispose();

        private CsvRecord? ReadNext() => _reader.Read() is { } row ? new CsvRecord(row) : null;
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

        /// <summary>Файлы, в которые распределены серии текущего прохода.</summary>
        public List<string> Parts { get; } = [];

        public int RunsInPass { get; set; }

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
