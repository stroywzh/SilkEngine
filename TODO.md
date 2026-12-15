# TODO List

> 2026-12-15 清理：删除已完成、失效或引用旧命名空间的条目；只保留当前仍未完成的事项。当前项目结构见 `AGENTS.md`。

## 测试

- 重建自动化测试项目与测试内容。当前 `tests/` 被 `.gitignore` 忽略，`SilkEngine.slnx` 中的测试项目被注释；`SandBox --scene-checks` 只写日志，不能替代可回归测试。
- 处理 `SilkEngine.csproj` 中遗留的 `InternalsVisibleTo("SilkEngine.Asset.Tests")`：恢复对应测试项目或删除该项。
- *用户批注：测试这方面暂缓*

## 资产身份 / 导入

- 缺少或损坏 sidecar 时会生成新的资产 GUID；源文件移动而 sidecar 未跟随移动时也会丢失旧身份，导致已有引用断开。需要中心化的资产索引/恢复策略，保证内容更新和路径变化不改变资产身份。
- 场景/预制体的 source 文档仍以资产路径引用，只有导入后的 artifact 保存 GUID。若要求 source 文档也能抵抗路径移动，需要补充重命名联动或引用修正机制。

## 渲染

- `src/SilkEngine.Rendering/BuiltIn/OpenGLDevice.cs`：纹理内部格式仍固定为 RGBA8，`TextureColorSpace` 目前只是元数据；补充 sRGB 内部格式。
- `src/SilkEngine/Rendering/Assets/AssetUploadScheduler.cs`：上传待处理列表仍使用 `List<AssetGuid>.Contains` 做线性扫描，待有 1000 draw 基线后再评估替换。
- `src/SilkEngine/Rendering/Assets/IAssetUploader.cs`、`RenderAssetBindingTable.cs`：上传器扩展策略仍未定；`IAssetUploader` 为 internal，公开构造器硬编码内置上传器，只有 internal 构造器可注入自定义集合。

## PNG 解码

- `src/SilkEngine.Editor/Asset/Importing/Formats/Texture/Decoding/Png/PngChunk.cs`：当前只有单 chunk 256 MiB 上限，缺少 chunk 数量与总数据量上限；补充解码器硬化限制。

## 技术债

- `src/SilkEngine/Asset/Internal/Module/TextureJsonModule.cs` 使用 `ModuleInitializer` 注册转换器，触发 CA2255；如果后续有显式初始化入口，改为显式注册。
- `src/SilkEngine/Rendering/RenderPipelineBase.cs` 仍有两个 CS8618（`_backend`、`_bindings`）既有警告。

## 暂缓

- 多设备/第二渲染后端：当前无第二后端实现，暂不做相应防御。
- 音频：仓库中暂无 Audio/Sound/Wave/Ogg 实现。
