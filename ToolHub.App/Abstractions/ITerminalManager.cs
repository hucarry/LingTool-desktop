using ToolHub.App.Models;
using ToolHub.App.Runtime;

namespace ToolHub.App;

/// <summary>
/// 管理内置 PTY 交互式终端会话及在其内执行工具的服务。
/// </summary>
public interface ITerminalManager : IDisposable
{
    /// <summary>
    /// 异步创建并启动一个新终端实例。
    /// </summary>
    /// <param name="title">终端选项卡标题。</param>
    /// <param name="shell">要启动的 Shell 类型（如 powershell, cmd 等）。</param>
    /// <param name="cwd">默认工作目录。</param>
    /// <param name="toolType">若随带启动工具，指定工具类型。</param>
    /// <param name="runtimePath">环境解释器路径。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>返回创建成功的终端会话概要信息。</returns>
    Task<TerminalInfo> StartTerminalAsync(
        string? title = null,
        string? shell = null,
        string? cwd = null,
        string? toolType = null,
        string? runtimePath = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// 向指定的终端发送用户输入数据。
    /// </summary>
    /// <param name="terminalId">终端唯一 ID。</param>
    /// <param name="data">输入的原始字符数据。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>若输入发送成功返回 true，否则返回 false。</returns>
    Task<bool> SendInputAsync(string terminalId, string data, CancellationToken cancellationToken = default);

    /// <summary>
    /// 调整终端界面视口的大小列数和行数。
    /// </summary>
    /// <param name="terminalId">终端唯一 ID。</param>
    /// <param name="cols">视口列数。</param>
    /// <param name="rows">视口行数。</param>
    void ResizeTerminal(string terminalId, int cols, int rows);

    /// <summary>
    /// 异步在指定的终端会话（若为空则新建）中以命令行激活的方式执行指定开发工具。
    /// </summary>
    /// <param name="terminalId">终端 ID。若为空或不存在，则自动新建一个终端会话。</param>
    /// <param name="tool">执行工具实体。</param>
    /// <param name="resolvedCommand">解析得到的命令参数对象。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task RunToolInTerminalAsync(
        string? terminalId,
        RunnableTool tool,
        ResolvedRunCommand resolvedCommand,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// 停止并销毁指定 ID 的终端会话。
    /// </summary>
    /// <param name="terminalId">终端唯一 ID。</param>
    void StopTerminal(string terminalId);

    /// <summary>
    /// 获取当前所有正在活跃运行的终端会话信息列表。
    /// </summary>
    /// <returns>返回终端会话信息集合。</returns>
    IEnumerable<TerminalInfo> GetTerminals();
}
