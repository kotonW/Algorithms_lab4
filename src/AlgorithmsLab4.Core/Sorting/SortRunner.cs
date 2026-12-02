namespace AlgorithmsLab4.Core.Sorting;

/// <summary>
/// Реализации четырёх алгоритмов внутренней сортировки. Каждый алгоритм —
/// итератор: он не только сортирует массив, но и «отдаёт» по одному событию,
/// чтобы графический интерфейс мог показать процесс по шагам.
/// </summary>
public static class SortRunner
{
    /// <summary>
    /// Запускает выбранный алгоритм. Переданный массив сортируется на месте.
    /// </summary>
    public static IEnumerable<SortEvent> Run(SortAlgorithm algorithm, int[] values)
    {
        ArgumentNullException.ThrowIfNull(values);

        return algorithm switch
        {
            SortAlgorithm.SelectSort => SelectSort(values),
            SortAlgorithm.BubbleSort => BubbleSort(values),
            SortAlgorithm.HeapSort => HeapSort(values),
            SortAlgorithm.QuickSort => QuickSort(values),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Неизвестный алгоритм сортировки."),
        };
    }

    /// <summary>
    /// Сортировка выбором. На каждом проходе находим минимум в неотсортированной
    /// части и ставим его в начало этой части.
    /// </summary>
    private static IEnumerable<SortEvent> SelectSort(int[] values)
    {
        var n = values.Length;
        yield return SortEvent.Message(
            values,
            "Сортировка выбором: на каждом проходе ищем самый маленький элемент и ставим его в начало.");

        for (var start = 0; start < n - 1; start++)
        {
            var minIndex = start;
            yield return SortEvent.Message(
                values,
                $"Проход {start + 1}: ищем минимум среди элементов с {start}-го по {n - 1}-й.");

            for (var index = start + 1; index < n; index++)
            {
                yield return SortEvent.Compare(values, minIndex, index);

                if (values[index] < values[minIndex])
                {
                    minIndex = index;
                }
            }

            if (minIndex != start)
            {
                yield return SortEvent.Swap(
                    values,
                    start,
                    minIndex,
                    $"Минимум найден: {values[minIndex]}. Ставим его на позицию {start}.");
            }
            else
            {
                yield return SortEvent.Message(
                    values,
                    $"Минимум уже стоит на позиции {start} — переставлять не нужно.");
            }

            yield return SortEvent.MarkSorted(values, start);
        }

        if (n > 0)
        {
            yield return SortEvent.MarkSorted(values, n - 1);
        }
    }

    /// <summary>
    /// Сортировка пузырьком с двумя улучшениями: ранний выход, если обменов
    /// не было, и запоминание последнего обмена (хвост сразу считается готовым).
    /// </summary>
    private static IEnumerable<SortEvent> BubbleSort(int[] values)
    {
        var n = values.Length;
        yield return SortEvent.Message(
            values,
            "Сортировка пузырьком: большие числа «всплывают» вправо, как пузырьки в воде.");

        var end = n - 1;
        while (end > 0)
        {
            var swapped = false;
            var lastSwap = 0;

            yield return SortEvent.Message(
                values,
                $"Проход по элементам с 0-го по {end}-й. Если сосед слева больше соседа справа — меняем их.");

            for (var index = 0; index < end; index++)
            {
                yield return SortEvent.Compare(values, index, index + 1);

                if (values[index] > values[index + 1])
                {
                    yield return SortEvent.Swap(values, index, index + 1);
                    swapped = true;
                    lastSwap = index;
                }
            }

            var oldEnd = end;
            if (!swapped)
            {
                for (var index = oldEnd; index >= 0; index--)
                {
                    yield return SortEvent.MarkSorted(values, index);
                }

                yield break;
            }

            // Всё, что правее последнего обмена, уже стоит правильно.
            for (var index = oldEnd; index > lastSwap; index--)
            {
                yield return SortEvent.MarkSorted(values, index);
            }

            end = lastSwap;
        }

        if (n > 0)
        {
            yield return SortEvent.MarkSorted(values, 0);
        }
    }

    /// <summary>
    /// Пирамидальная сортировка: сначала строим max-пирамиду, затем по одному
    /// вынимаем максимум из корня и ставим его в конец массива.
    /// </summary>
    private static IEnumerable<SortEvent> HeapSort(int[] values)
    {
        var n = values.Length;
        if (n == 0)
        {
            yield break;
        }

        // Сначала строим дерево по шагам: на каждом шаге в него добавляется
        // ровно одна вершина. До запуска алгоритма дерева нет вовсе, поэтому
        // первый шаг показывает только корень, второй — корень и его левого
        // ребёнка и так далее.
        for (var index = 0; index < n; index++)
        {
            if (index == 0)
            {
                yield return SortEvent.AddNode(
                    values,
                    index,
                    $"Пирамидальная сортировка: строим дерево по шагам. Добавляем корень a[0] = {values[0]}.");
                continue;
            }

            var parent = (index - 1) / 2;
            yield return SortEvent.AddNode(
                values,
                index,
                $"Добавляем вершину a[{index}] = {values[index]}; её родитель — a[{parent}] = {values[parent]}.");
        }

        yield return SortEvent.Message(
            values,
            "Дерево построено. Шаг 1. Превращаем его в max-пирамиду: просеиваем вершины снизу вверх, начиная с последнего родителя.");

        for (var root = n / 2 - 1; root >= 0; root--)
        {
            foreach (var sortEvent in SiftDown(values, root, n))
            {
                yield return sortEvent;
            }
        }

        yield return SortEvent.Message(
            values,
            "Шаг 2. В корне пирамиды теперь максимум. Меняем его с последним элементом и восстанавливаем пирамиду.");

        for (var end = n - 1; end > 0; end--)
        {
            yield return SortEvent.Swap(
                values,
                0,
                end,
                $"Максимум {values[0]} переносим в конец неотсортированной части (позиция {end}).");
            yield return SortEvent.MarkSorted(values, end);

            foreach (var sortEvent in SiftDown(values, 0, end))
            {
                yield return sortEvent;
            }
        }

        if (n > 0)
        {
            yield return SortEvent.MarkSorted(values, 0);
        }
    }

    /// <summary>
    /// «Просеивает» элемент вниз по пирамиде, восстанавливая свойство max-пирамиды.
    /// </summary>
    private static IEnumerable<SortEvent> SiftDown(int[] values, int root, int count)
    {
        while (true)
        {
            var child = root * 2 + 1;
            if (child >= count)
            {
                yield break;
            }

            if (child + 1 < count)
            {
                yield return SortEvent.Compare(values, child, child + 1);

                if (values[child + 1] > values[child])
                {
                    child++;
                }
            }

            yield return SortEvent.Compare(values, root, child);

            if (values[root] >= values[child])
            {
                yield break;
            }

            yield return SortEvent.Swap(
                values,
                root,
                child,
                $"Родитель {values[root]} меньше ребёнка {values[child]} — поднимаем ребёнка выше.");
            root = child;
        }
    }

    /// <summary>
    /// Быстрая сортировка Хоара с разделением «с двух сторон». Опорный элемент
    /// выбирается в середине диапазона и остаётся на своём месте: в начало его
    /// никто не переносит. Левый указатель идёт вправо, правый — влево; когда
    /// они находят пару «большой слева — маленький справа», элементы меняются
    /// местами. После прохода указателей опорный элемент при необходимости
    /// переносится на границу частей, чтобы сразу занять окончательную позицию.
    /// Рекурсия заменена явным стеком.
    /// </summary>
    private static IEnumerable<SortEvent> QuickSort(int[] values)
    {
        if (values.Length == 0)
        {
            yield break;
        }

        yield return SortEvent.Message(
            values,
            "Быстрая сортировка: опорный элемент берём посередине и оставляем на месте. Указатели идут с двух концов навстречу друг другу.");

        var stack = new Stack<(int Low, int High)>();
        stack.Push((0, values.Length - 1));

        while (stack.Count > 0)
        {
            var (low, high) = stack.Pop();
            if (low > high)
            {
                continue;
            }

            if (low == high)
            {
                yield return SortEvent.MarkSorted(values, low);
                continue;
            }

            // Опорный элемент выбираем ровно в середине диапазона и не трогаем
            // его заранее: он остаётся там, где стоял. На уже отсортированном
            // массиве это не даёт алгоритму уйти в худший случай O(n²).
            var middle = low + ((high - low) / 2);
            var pivot = values[middle];
            var pivotIndex = middle;
            yield return SortEvent.Pivot(
                values,
                middle,
                $"Опорный элемент — середина диапазона: a[{middle}] = {pivot}. Оставляем его на месте, а указатели пойдут с двух сторон.");

            var left = low;
            var right = high;

            while (left <= right)
            {
                // Левый указатель двигается вправо, пока встречает элементы
                // строго меньше опорного.
                while (left <= right)
                {
                    // Сам опорный элемент с собой не сравниваем.
                    if (left == pivotIndex)
                    {
                        break;
                    }

                    yield return SortEvent.Compare(
                        values,
                        left,
                        pivotIndex,
                        $"Левый указатель: сравниваем a[{left}] = {values[left]} с опорным a[{pivotIndex}] = {pivot}.");

                    if (values[left] < pivot)
                    {
                        left++;
                    }
                    else
                    {
                        break;
                    }
                }

                // Правый указатель двигается влево, пока встречает элементы
                // строго больше опорного.
                while (left <= right)
                {
                    if (right == pivotIndex)
                    {
                        break;
                    }

                    yield return SortEvent.Compare(
                        values,
                        right,
                        pivotIndex,
                        $"Правый указатель: сравниваем a[{right}] = {values[right]} с опорным a[{pivotIndex}] = {pivot}.");

                    if (values[right] > pivot)
                    {
                        right--;
                    }
                    else
                    {
                        break;
                    }
                }

                if (left > right)
                {
                    break;
                }

                if (left != right)
                {
                    yield return SortEvent.Swap(
                        values,
                        left,
                        right,
                        $"Слева стоит {values[left]}, а справа — {values[right]}. Меняем их местами: меньший уходит влево, больший — вправо.");

                    // Если в обмене участвовал сам опорный элемент, он переехал.
                    // Запоминаем новый индекс и сразу обновляем фиолетовую
                    // подсветку, чтобы она показывала реальное положение.
                    if (pivotIndex == left)
                    {
                        pivotIndex = right;
                        yield return SortEvent.Pivot(
                            values,
                            pivotIndex,
                            $"Опорный элемент {pivot} переместился на позицию {pivotIndex} вместе с обменом.");
                    }
                    else if (pivotIndex == right)
                    {
                        pivotIndex = left;
                        yield return SortEvent.Pivot(
                            values,
                            pivotIndex,
                            $"Опорный элемент {pivot} переместился на позицию {pivotIndex} вместе с обменом.");
                    }
                }

                left++;
                right--;
            }

            // После остановки указателей right < left: слева от границы стоят
            // элементы не больше опорного, справа — не меньше. Если указатели
            // разошлись через один элемент, он равен опорному и уже стоит на
            // своём месте — сразу отмечаем его отсортированным.
            var gapStart = right + 1;
            var gapEnd = left - 1;
            for (var index = gapStart; index <= gapEnd; index++)
            {
                yield return SortEvent.MarkSorted(
                    values,
                    index,
                    $"Элемент a[{index}] = {values[index]} равен опорному и уже стоит на своём месте.");
            }

            // Сам опорный элемент после прохода указателей может оказаться не
            // на границе, а внутри одной из частей. Чтобы его позиция всегда
            // была окончательной, переносим его на ближайшую границу: в левую
            // часть — на позицию right, в правую — на позицию left. Обмен идёт
            // внутри одной части, поэтому разделение «меньше/больше» не ломается.
            if (pivotIndex <= right)
            {
                if (pivotIndex != right)
                {
                    yield return SortEvent.Swap(
                        values,
                        pivotIndex,
                        right,
                        $"Ставим опорный элемент {pivot} на окончательную позицию {right}.");
                }

                yield return SortEvent.MarkSorted(
                    values,
                    right,
                    $"Опорный элемент {pivot} занял окончательную позицию {right}: слева — не больше, справа — не меньше.");

                stack.Push((left, high));
                stack.Push((low, right - 1));
            }
            else if (pivotIndex >= left)
            {
                if (pivotIndex != left)
                {
                    yield return SortEvent.Swap(
                        values,
                        pivotIndex,
                        left,
                        $"Ставим опорный элемент {pivot} на окончательную позицию {left}.");
                }

                yield return SortEvent.MarkSorted(
                    values,
                    left,
                    $"Опорный элемент {pivot} занял окончательную позицию {left}: слева — не больше, справа — не меньше.");

                stack.Push((left + 1, high));
                stack.Push((low, right));
            }
            else
            {
                // Опорный элемент оказался единственным элементом между
                // указателями и уже отмечен в цикле выше.
                stack.Push((left, high));
                stack.Push((low, right));
            }
        }
    }
}
