using Photino.NET;

namespace ToolHub.App;

/// <summary>
/// 提供本地宿主窗口的文件选择器对话框服务。
/// </summary>
internal interface IFileDialogService
{
    /// <summary>
    /// 显示 Python 解释器可执行文件选择对话框。
    /// </summary>
    /// <param name="window">宿主窗口实例。</param>
    /// <param name="defaultPath">默认打开的文件路径或目录。</param>
    /// <returns>若用户确认选择，则返回文件绝对路径，否则返回 null。</returns>
    string? ShowPythonPicker(PhotinoWindow window, string? defaultPath);

    /// <summary>
    /// 显示通用的单选文件选择对话框。
    /// </summary>
    /// <param name="window">宿主窗口实例。</param>
    /// <param name="title">对话框标题。</param>
    /// <param name="defaultPath">默认打开的路径。</param>
    /// <param name="filter">过滤规则（例如：*.py, *.exe）。</param>
    /// <param name="purpose">使用目的标识，用于定制行为或辅助选择默认路径。</param>
    /// <returns>若用户选择文件，则返回路径，否则为 null。</returns>
    string? ShowFilePicker(
        PhotinoWindow window,
        string title,
        string? defaultPath,
        string? filter,
        string? purpose
    );
}
