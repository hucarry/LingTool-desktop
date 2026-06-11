using ToolHub.App.Models;

namespace ToolHub.App;

/// <summary>
/// 定义本地开发工具注册表的读写和管理服务。
/// </summary>
public interface IToolRegistry
{
    /// <summary>
    /// 获取当前注册的所有工具的列表（含有效性验证结果）。
    /// </summary>
    /// <returns>返回工具实体列表。</returns>
    IReadOnlyList<ToolItem> GetTools();

    /// <summary>
    /// 根据唯一标识获取指定工具信息。
    /// </summary>
    /// <param name="toolId">工具的唯一 ID。</param>
    /// <returns>若找到则返回工具实体，否则返回 null。</returns>
    ToolItem? GetToolById(string toolId);

    /// <summary>
    /// 向注册表添加一个新工具配置。
    /// </summary>
    /// <param name="source">工具定义实体模型。</param>
    /// <returns>返回添加后的工具实体信息。</returns>
    ToolItem AddTool(ToolDefinition source);

    /// <summary>
    /// 更新已有的工具配置。
    /// </summary>
    /// <param name="source">更新后的工具定义实体模型。</param>
    /// <returns>返回更新后的工具实体信息。</returns>
    ToolItem UpdateTool(ToolDefinition source);

    /// <summary>
    /// 批量删除指定的工具配置。
    /// </summary>
    /// <param name="toolIds">待删除的工具 ID 集合。</param>
    /// <returns>返回成功删除的工具数量。</returns>
    int DeleteTools(IReadOnlyCollection<string> toolIds);
}
