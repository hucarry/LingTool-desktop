using ToolHub.App.Models;

namespace ToolHub.App;

/// <summary>
/// 定义 AI 引擎配置服务，支持模型的管理、连通性测试以及流式聊天。
/// </summary>
internal interface IAiSettingsService
{
    /// <summary>
    /// 获取当前可用于前端回显的 AI 设置视图信息。
    /// </summary>
    /// <returns>返回包含解密后密钥状态等信息的视图对象。</returns>
    AiSettingsView GetSettingsView();

    /// <summary>
    /// 保存并持久化 AI 设置信息。
    /// </summary>
    /// <param name="request">保存请求的负载模型。</param>
    /// <returns>返回更新后的 AI 设置视图对象。</returns>
    AiSettingsView SaveSettings(SaveAiSettingsRequest request);

    /// <summary>
    /// 测试与 API 基础地址（Base URL）的网络连接连通性。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>返回连通性测试结果，包含支持的模型列表。</returns>
    Task<AiConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 测试特定大语言模型的调用响应状态。
    /// </summary>
    /// <param name="model">待测试的模型名称。若为空则测试当前配置中的默认模型。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>返回模型调用测试结果。</returns>
    Task<AiModelTestResult> TestModelAsync(string? model, CancellationToken cancellationToken = default);

    /// <summary>
    /// 发送流式聊天请求，异步接收大模型的回复分片。
    /// </summary>
    /// <param name="messages">上下文聊天历史消息列表。</param>
    /// <param name="onChunk">收到每个文本分片时的回调处理动作。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>表示异步操作的 Task 任务。</returns>
    Task SendChatAsync(
        IReadOnlyList<AiChatMessage> messages,
        Action<string> onChunk,
        CancellationToken cancellationToken = default);
}
