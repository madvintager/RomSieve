using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RomSieve.App.ViewModels;

/// <summary>
/// A line of the list of the sources of the Collection step (<see cref="DirectoriesViewModel.SourceRows"/>), shown once
/// the sort has several sources: its rank, its folder and what is wrong with it (missing, inside another source), if
/// anything; and, while its path is edited in place (<see cref="DirectoriesViewModel.BeginEditSelectedSource"/>), the
/// text typed. Rebuilt by <see cref="DirectoriesViewModel"/> each time the sources change.
/// </summary>
public sealed partial class SourceRowViewModel(int index, string path, string? problem) : ObservableObject
{
    /// <summary>Place of the source in the list: 0 for the first one.</summary>
    public int Index { get; } = index;

    /// <summary>Rank shown in front of the folder, from 1.</summary>
    public string Rank { get; } = (index + 1).ToString(CultureInfo.CurrentCulture);

    public string Path { get; } = path;

    /// <summary>Why the sort would refuse this source (missing, the same as another, inside another); <c>null</c> when fine.</summary>
    public string? Problem { get; } = problem;

    public bool HasProblem => Problem is not null;

    /// <summary>The whole folder, which the line may cut, then what is wrong with it.</summary>
    public string Tooltip => Problem is null ? Path : $"{Path}\n{Problem}";

    /// <summary>Whether the path of the line is edited in place: the line then shows a field instead of its folder.</summary>
    [ObservableProperty]
    private bool _isEditing;

    /// <summary>Text of the field of the line while it is edited; it becomes its folder when the edit is committed.</summary>
    [ObservableProperty]
    private string _editText = string.Empty;
}
