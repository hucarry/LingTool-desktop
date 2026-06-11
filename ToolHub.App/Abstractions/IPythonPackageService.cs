using ToolHub.App.Models;

namespace ToolHub.App;

/// <summary>
/// 管理指定 Python 解释器环境下的 Pip 第三方包的查询、安装与卸载服务。
/// </summary>
public interface IPythonPackageService
{
    /// <summary>
    /// 获取指定 Python 解释器环境下已安装的 Pip 包列表。
    /// </summary>
    /// <param name="pythonPath">Python 解释器可执行文件路径。若为空，则由环境自适应探测寻找可用 Python。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>返回包含已安装包列表的查询结果。</returns>
    Task<PythonPackageQueryResult> GetInstalledPackagesAsync(
        string? pythonPath,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// 在指定的 Python 解释器环境下安装一个新的 Pip 模块包。
    /// </summary>
    /// <param name="pythonPath">Python 解释器路径。为空则自动寻检。</param>
    /// <param name="packageName">待安装的第三方包的名称。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>返回安装结果详情。</returns>
    Task<PythonPackageInstallResult> InstallPackageAsync(
        string? pythonPath,
        string packageName,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// 在指定的 Python 解释器环境下卸载已有的 Pip 模块包。
    /// </summary>
    /// <param name="pythonPath">Python 解释器路径。为空则自动寻检。</param>
    /// <param name="packageName">待卸载的第三方包的名称。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>返回卸载结果详情。</returns>
    Task<PythonPackageInstallResult> UninstallPackageAsync(
        string? pythonPath,
        string packageName,
        CancellationToken cancellationToken = default
    );
}
