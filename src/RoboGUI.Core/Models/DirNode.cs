using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RoboGUI.Core.Models;

/// <summary>
/// 源目录树中的一个节点。选择状态按子树级联；文件级排除记在所属目录的排除集中，
/// 因此"全选"零成本（不构造选中集），大目录也不会因选择状态膨胀。
/// </summary>
public sealed class DirNode : ObservableObject
{
    private readonly HashSet<string> _excludedFiles = new(StringComparer.OrdinalIgnoreCase);
    private SelectionState _state = SelectionState.Checked;
    private SelectionState _childDefault = SelectionState.Checked;
    private bool _isExpanded;
    private bool _childrenLoaded;
    private bool _filesLoaded;
    private bool _suspendFileSync;
    private string? _error;

    public DirNode(string fullPath, string name, DirNode? parent = null)
    {
        FullPath = fullPath;
        Name = name;
        Parent = parent;
    }

    public string FullPath { get; }

    public string Name { get; }

    public DirNode? Parent { get; }

    public int Depth => Parent is null ? 0 : Parent.Depth + 1;

    public ObservableCollection<DirNode> Children { get; } = [];

    public ObservableCollection<FileItem> Files { get; } = [];

    /// <summary>本目录中被用户取消勾选的文件名（仅名字，与本目录同级）。</summary>
    public IReadOnlyCollection<string> ExcludedFiles => _excludedFiles;

    public int ExcludedCount => _excludedFiles.Count;

    /// <summary>本目录直属文件数量（扫描得出，不代表已载入 Files）。</summary>
    public int DirectFileCount { get; private set; }

    public long DirectBytes { get; private set; }

    public bool ChildrenLoaded
    {
        get => _childrenLoaded;
        private set => SetProperty(ref _childrenLoaded, value);
    }

    public bool FilesLoaded
    {
        get => _filesLoaded;
        private set => SetProperty(ref _filesLoaded, value);
    }

    public bool HasChildren => Children.Count > 0 || ChildrenLoaded;

    public string? Error
    {
        get => _error;
        private set
        {
            if (SetProperty(ref _error, value))
            {
                OnPropertyChanged(nameof(InfoText));
            }
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public SelectionState State => _state;

    /// <summary>复选框绑定目标：true=全选，false=未选，null=部分选中。</summary>
    public bool? IsChecked
    {
        get => _state switch
        {
            SelectionState.Checked => true,
            SelectionState.Unchecked => false,
            _ => null,
        };
        set => SetSelection(value is false ? SelectionState.Unchecked : SelectionState.Checked);
    }

    /// <summary>任意节点的勾选状态变化后，会在根节点上触发一次（供界面做防抖刷新）。</summary>
    public event EventHandler? SelectionChanged;

    public string InfoText
    {
        get
        {
            if (Error is not null)
            {
                return Error;
            }

            if (Parent is null)
            {
                // 一级目录（源根）：递归统计自身与所有子目录中选中的文件
                var (files, bytes, excluded) = ComputeSelectedRecursive();
                var recursiveText = $"{files:N0} 个文件 · {SizeFormatter.Format(bytes)}（含子目录）";
                return excluded > 0 ? $"{recursiveText} · 已排除 {excluded}" : recursiveText;
            }

            var selected = Math.Max(0, DirectFileCount - _excludedFiles.Count);
            var text = $"{SizeFormatter.FormatCount(selected)} 个文件 · {SizeFormatter.Format(DirectBytes)}";
            return _excludedFiles.Count > 0 ? $"{text}（已排除 {_excludedFiles.Count}）" : text;
        }
    }

    private (int Files, long Bytes, int Excluded) ComputeSelectedRecursive()
    {
        var files = 0;
        var bytes = 0L;
        var excluded = 0;

        Walk(this);
        return (files, bytes, excluded);

        void Walk(DirNode node)
        {
            if (node._state == SelectionState.Unchecked)
            {
                return;
            }

            files += Math.Max(0, node.DirectFileCount - node._excludedFiles.Count);
            bytes += node.SelectedDirectBytes;
            excluded += node._excludedFiles.Count;

            foreach (var child in node.Children)
            {
                Walk(child);
            }
        }
    }

    /// <summary>本节点自身可见的选中文件字节数（不含子目录）。</summary>
    public long SelectedDirectBytes
    {
        get
        {
            if (_excludedFiles.Count == 0)
            {
                return DirectBytes;
            }

            long excludedBytes = 0;
            foreach (var file in Files)
            {
                if (!file.IsSelected)
                {
                    excludedBytes += file.Length;
                }
            }

            return Math.Max(0, DirectBytes - excludedBytes);
        }
    }

    public void SetScanSummary(int fileCount, long bytes)
    {
        DirectFileCount = fileCount;
        DirectBytes = bytes;
        RefreshUpwards();
        OnPropertyChanged(nameof(InfoText));
        OnPropertyChanged(nameof(SelectedDirectBytes));
    }

    public void SetError(string? message)
    {
        Error = message;
    }

    public void MarkChildrenLoaded()
    {
        ChildrenLoaded = true;
        OnPropertyChanged(nameof(HasChildren));
    }

    public void AttachChild(DirNode child)
    {
        Children.Add(child);
        OnPropertyChanged(nameof(HasChildren));
        child.ApplySubtree(_childDefault);
        child.RefreshUpwards();
    }

    public void AttachFile(FileItem file)
    {
        Files.Add(file);
        file.PropertyChanged += OnFilePropertyChanged;
        if (_state == SelectionState.Unchecked && file.IsSelected)
        {
            _suspendFileSync = true;
            try
            {
                file.IsSelected = false;
            }
            finally
            {
                _suspendFileSync = false;
            }
        }
    }

    public void MarkFilesLoaded()
    {
        FilesLoaded = true;
        OnPropertyChanged(nameof(InfoText));
    }

    /// <summary>整树/整子树设置勾选状态。</summary>
    public void SetSelection(SelectionState state)
    {
        if (state == SelectionState.Partial)
        {
            state = SelectionState.Checked;
        }

        ApplySubtree(state);
        Parent?.RefreshUpwards();
        OnPropertyChanged(nameof(InfoText));
        RaiseSelectionChanged();
    }

    /// <summary>用户点击某个文件复选框时调用（也可直接改 FileItem.IsSelected）。</summary>
    public void SetFileSelected(FileItem file, bool selected)
    {
        if (file.IsSelected != selected)
        {
            file.IsSelected = selected;
            return;
        }

        if (selected)
        {
            _excludedFiles.Remove(file.Name);
        }
        else
        {
            _excludedFiles.Add(file.Name);
        }

        RefreshUpwards();
    }

    /// <summary>把本节点及所有祖先的状态按子节点重新计算。</summary>
    public void RefreshUpwards()
    {
        DirNode? node = this;
        while (node is not null)
        {
            node.SetStateCore(node.ComputeState());
            node.OnPropertyChanged(nameof(InfoText));
            node = node.Parent;
        }

        RaiseSelectionChanged();
    }

    private void RaiseSelectionChanged()
    {
        var root = this;
        while (root.Parent is not null)
        {
            root = root.Parent;
        }

        var handler = root.SelectionChanged;
        if (handler is null)
        {
            return;
        }

        try
        {
            handler(root, EventArgs.Empty);
        }
        catch (Exception)
        {
            // 界面刷新失败不应影响选择状态
        }
    }

    public SelectionState ComputeState()
    {
        var selectedFiles = Math.Max(0, DirectFileCount - _excludedFiles.Count);
        var measurable = DirectFileCount > 0 || Children.Count > 0;
        if (!measurable)
        {
            return _childDefault == SelectionState.Unchecked ? SelectionState.Unchecked : SelectionState.Checked;
        }

        var anyIncluded = selectedFiles > 0;
        var allIncluded = selectedFiles >= DirectFileCount;

        foreach (var child in Children)
        {
            if (child._state != SelectionState.Unchecked)
            {
                anyIncluded = true;
            }

            if (child._state != SelectionState.Checked)
            {
                allIncluded = false;
            }
        }

        if (!anyIncluded)
        {
            return SelectionState.Unchecked;
        }

        return allIncluded ? SelectionState.Checked : SelectionState.Partial;
    }

    private void ApplySubtree(SelectionState state)
    {
        SetStateCore(state);
        _childDefault = state;

        _suspendFileSync = true;
        try
        {
            _excludedFiles.Clear();
            foreach (var file in Files)
            {
                file.IsSelected = state == SelectionState.Checked;
            }

            foreach (var child in Children)
            {
                child.ApplySubtree(state);
            }
        }
        finally
        {
            _suspendFileSync = false;
        }

        OnPropertyChanged(nameof(InfoText));
    }

    private void SetStateCore(SelectionState state)
    {
        if (_state == state)
        {
            return;
        }

        _state = state;
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(IsChecked));
    }

    private void OnFilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_suspendFileSync || e.PropertyName != nameof(FileItem.IsSelected) || sender is not FileItem file)
        {
            return;
        }

        if (file.IsSelected)
        {
            _excludedFiles.Remove(file.Name);
        }
        else
        {
            _excludedFiles.Add(file.Name);
        }

        RefreshUpwards();
        OnPropertyChanged(nameof(InfoText));
    }
}
