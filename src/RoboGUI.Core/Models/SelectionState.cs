namespace RoboGUI.Core.Models;

/// <summary>目录的勾选状态。Partial 表示其子树内只有部分内容被选中。</summary>
public enum SelectionState
{
    Unchecked = 0,
    Partial = 1,
    Checked = 2,
}
