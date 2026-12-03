namespace AlgorithmsLab4.Core.ExternalSort;

/// <summary>
/// Метод внешней сортировки, выбранный пользователем.
/// </summary>
public enum ExternalSortMethod
{
    /// <summary>Прямое слияние: серии длиной 1, 2, 4, … попарно сливаются из двух файлов.</summary>
    DirectMerge,

    /// <summary>Естественное слияние: серии — уже упорядоченные участки файла, сливаются попарно.</summary>
    NaturalMerge,

    /// <summary>Многопутевое слияние: серии по нескольким файлам, слияние — цепочка попарных слияний.</summary>
    MultiwayMerge,
}
