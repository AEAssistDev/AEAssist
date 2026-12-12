using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AEAssist4.ReleaseTool.Models;

// ACR 包多选列表项。
public sealed class AcrPackageChoice : INotifyPropertyChanged
{
    private bool _isSelected;

    public AcrPackageChoice(string folderName, bool isSelected)
    {
        FolderName = folderName;
        _isSelected = isSelected;
    }

    public string FolderName { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;

            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public override string ToString() => FolderName;
}
