# 迁移到 NuGet 包引用

## 变更日期
2026-06-22

## 变更内容

将项目中的 Photino 源码依赖替换为 NuGet 包引用。

### 移除的源码依赖
- `photino.NET/` - Photino.NET 源码仓库
- `photino.Native/` - Photino.Native 原生库源码

### 新增的 NuGet 包
- `Photino.NET` 版本 `4.0.16`

## 修改的文件

### ToolHub.sln
- 移除了 `photino.NET` 解决方案文件夹
- 移除了 `Photino.NET` 项目引用
- 移除了相关的构建配置

### ToolHub.App/ToolHub.App.csproj
- 将 `<ProjectReference Include="..\photino.NET\Photino.NET\Photino.NET.csproj" />` 替换为 `<PackageReference Include="Photino.NET" Version="4.0.16" />`
- 移除了本地原生库的复制逻辑 (`CopyLocalNativeLibs` Target)
- 移除了手动引入 `Photino.Native.dll` 和 `WebView2Loader.dll` 的配置

## 验证结果

✅ 编译成功 (Debug 配置)
✅ 所有单元测试通过 (47/47)

## 清理步骤

现在可以安全地删除以下目录：
```bash
# 这些目录已在 .gitignore 中排除
rm -rf photino.NET/
rm -rf photino.Native/
```

## 优势

1. **简化依赖管理** - 不再需要维护本地源码副本
2. **减少仓库体积** - 移除了两个大型子仓库
3. **版本稳定性** - 使用官方发布的稳定版本
4. **自动更新** - 可以通过 NuGet 包管理器轻松更新版本

## 注意事项

- NuGet 包 `Photino.NET 4.0.16` 已包含所有必要的原生库
- 原生库会自动通过 NuGet 的 `runtimes` 机制部署到正确位置
- 不需要手动复制 `Photino.Native.dll` 或 `WebView2Loader.dll`
