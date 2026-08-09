namespace ToolHub.App;

/// <summary>
/// 定义诊断信息导出包管理服务。
/// </summary>
internal interface IDiagnosticBundleService
{
    /// <summary>
    /// 导出系统诊断文件包（包含配置、系统状态及日志等信息，并压缩为 ZIP 文件）。
    /// </summary>
    /// <param name="outputDirectory">可选指定的输出目录路径。若为 null，则导出至用户桌面下的默认文件夹。</param>
    /// <returns>返回诊断导出包的结果记录。</returns>
    DiagnosticBundleResult Export(
        string? outputDirectory = null,
        CancellationToken cancellationToken = default);
}
