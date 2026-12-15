using RoboGUI.Core.Models;
using Xunit;

namespace RoboGUI.Core.Tests;

public sealed class DirNodeSelectionTests
{
    private static DirNode CreateTree()
    {
        var root = new DirNode(@"C:\root", "root");
        var a = new DirNode(@"C:\root\a", "a", root);
        var b = new DirNode(@"C:\root\b", "b", root);
        root.AttachChild(a);
        root.AttachChild(b);

        a.SetScanSummary(3, 300);
        b.SetScanSummary(2, 200);
        root.SetScanSummary(1, 100);
        return root;
    }

    [Fact]
    public void NewTree_IsFullyChecked()
    {
        var root = CreateTree();

        Assert.Equal(SelectionState.Checked, root.State);
        Assert.True(root.IsChecked);
        Assert.Equal(SelectionState.Checked, root.Children[0].State);
    }

    [Fact]
    public void UncheckOneChild_ParentBecomesPartial()
    {
        var root = CreateTree();

        root.Children[1].SetSelection(SelectionState.Unchecked);

        Assert.Equal(SelectionState.Partial, root.State);
        Assert.Null(root.IsChecked);
        Assert.Equal(SelectionState.Unchecked, root.Children[1].State);
    }

    [Fact]
    public void UncheckRoot_CascadesToAllChildren()
    {
        var root = CreateTree();

        root.SetSelection(SelectionState.Unchecked);

        Assert.Equal(SelectionState.Unchecked, root.State);
        Assert.All(root.Children, c => Assert.Equal(SelectionState.Unchecked, c.State));
    }

    [Fact]
    public void ExcludingFile_MakesOwningFolderPartial()
    {
        var root = CreateTree();
        var a = root.Children[0];
        var file = new FileItem("x.txt", @"C:\root\a\x.txt", 10, DateTime.UtcNow);
        a.AttachFile(file);
        a.MarkFilesLoaded();

        file.IsSelected = false;

        Assert.Equal(SelectionState.Partial, a.State);
        Assert.Contains("x.txt", a.ExcludedFiles);
        Assert.Equal(SelectionState.Partial, root.State);
    }

    [Fact]
    public void RecheckingFolder_ClearsFileExclusions()
    {
        var root = CreateTree();
        var a = root.Children[0];
        var file = new FileItem("x.txt", @"C:\root\a\x.txt", 10, DateTime.UtcNow);
        a.AttachFile(file);
        file.IsSelected = false;

        a.SetSelection(SelectionState.Checked);

        Assert.Empty(a.ExcludedFiles);
        Assert.True(file.IsSelected);
    }

    [Fact]
    public void FileExclusion_IsReportedToRootViaEvent()
    {
        var root = CreateTree();
        var a = root.Children[0];
        var file = new FileItem("x.txt", @"C:\root\a\x.txt", 10, DateTime.UtcNow);
        a.AttachFile(file);

        var raised = 0;
        root.SelectionChanged += (_, _) => raised++;

        file.IsSelected = false;

        Assert.True(raised > 0);
    }

    [Fact]
    public void SelectedDirectBytes_SubtractsExcludedFiles()
    {
        var node = new DirNode(@"C:\root\a", "a");
        var keep = new FileItem("keep.txt", @"C:\root\a\keep.txt", 400, DateTime.UtcNow);
        var skip = new FileItem("skip.txt", @"C:\root\a\skip.txt", 600, DateTime.UtcNow);
        node.AttachFile(keep);
        node.AttachFile(skip);
        node.SetScanSummary(2, 1000);

        skip.IsSelected = false;

        Assert.Equal(400, node.SelectedDirectBytes);
    }

    [Fact]
    public void InfoText_IsRecursiveForEveryNode()
    {
        var root = new DirNode(@"C:\root", "root");
        var a = new DirNode(@"C:\root\a", "a", root);
        var deep = new DirNode(@"C:\root\a\deep", "deep", a);
        root.AttachChild(a);
        a.AttachChild(deep);
        root.SetScanSummary(1, 100);
        a.SetScanSummary(2, 200);
        deep.SetScanSummary(3, 300);

        Assert.Contains("6 个文件", root.InfoText);
        Assert.Contains("600 B", root.InfoText);
        Assert.Contains("含子目录", root.InfoText);

        // 非根节点同样递归：a = 自身 2 个 + deep 3 个
        Assert.Contains("5 个文件", a.InfoText);
        Assert.Contains("500 B", a.InfoText);
        Assert.Contains("含子目录", a.InfoText);

        // 叶子节点没有子目录，不带"含子目录"
        Assert.Contains("3 个文件", deep.InfoText);
        Assert.DoesNotContain("含子目录", deep.InfoText);

        deep.SetSelection(SelectionState.Unchecked);

        Assert.Contains("3 个文件", root.InfoText);
        Assert.Contains("300 B", root.InfoText);
        Assert.Contains("2 个文件", a.InfoText);
        Assert.Contains("200 B", a.InfoText);
        Assert.Contains("含子目录", a.InfoText);
        Assert.Contains("0 个文件", deep.InfoText);
    }
}
