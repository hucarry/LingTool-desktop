using ToolHub.App.Models;
using ToolHub.App.Runtime;

namespace ToolHub.App;

/// <summary>
/// 管理后台独立进程方式运行开发工具的生命周期服务。
/// </summary>
public interface IProcessManager : IDisposable
{
    /// <summary>
    /// 异步启动并运行一个开发工具。
    /// </summary>
    /// <param name="tool">要执行的最小化工具实体数据。</param>
    /// <param name="resolvedCommand">解析生成的最终执行命令。</param>
    /// <returns>返回本次运行的记录摘要。</returns>
    RunInfo StartRun(RunnableTool tool, ResolvedRunCommand resolvedCommand);

    /// <summary>
    /// 停止指定运行标识的工具进程。
    /// </summary>
    /// <param name="runId">运行的唯一 ID。</param>
    /// <returns>若成功停止则返回 true，否则返回 false。</returns>
    Task<bool> StopRunAsync(string runId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取当前以及历史已结束的所有工具运行会话的列表。
    /// </summary>
    /// <returns>返回运行实体列表。</returns>
    IReadOnlyList<RunInfo> GetRuns();
}
