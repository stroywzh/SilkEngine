# TODO List

> 2026-12-15 清理：删除已完成、失效或引用旧命名空间的条目；只保留当前仍未完成的事项。当前项目结构见 `AGENTS.md`。

## 测试

- 重建自动化测试项目与测试内容。当前 `tests/` 被 `.gitignore` 忽略，`SilkEngine.slnx` 中的测试项目被注释；`SandBox --scene-checks` 只写日志，不能替代可回归测试。
- 处理 `SilkEngine.csproj` 中遗留的 `InternalsVisibleTo("SilkEngine.Asset.Tests")`：恢复对应测试项目或删除该项。
- *用户批注：测试这方面暂缓*

## 资产身份 / 导入（这是主要问题之一）

- 缺少或损坏 sidecar 时会生成新的资产 GUID；源文件移动而 sidecar 未跟随移动时也会丢失旧身份，导致已有引用断开。需要中心化的资产索引/恢复策略，保证内容更新和路径变化不改变资产身份。
- 场景/预制体的 source 文档仍以资产路径引用，只有导入后的 artifact 保存 GUID。若要求 source 文档也能抵抗路径移动，需要补充重命名联动或引用修正机制。

## 渲染

### 已识别薄弱项（先处理正确性与可诊断性）

- **[首阶段] 常量区容量和帧状态恢复**：`src/SilkEngine.Rendering/Constants/ConstantArena.cs` 当前每切片 64 KiB、每次写入按 256 B 对齐；一个相机常量加每 draw 常量后，容量上限约为 255 draw/帧。该数字是静态推算，未运行时复现。`UnlitMeshProgram.BeginFrame` 在写入前置 `_frameOpen`，写入异常后可能无法正常 `EndFrame`，应核对帧同步和 GPU 在途资源后处理容量策略与安全中止/状态复位。
- **[首阶段] 上传异常与一次性 payload**：`src/SilkEngine/Rendering/Assets/AssetUploadScheduler.cs` 在 uploader 抛异常时会释放 pin、移除 pending，并在 `finally` 消耗 payload；异常路径没有走普通失败计数和纹理 fallback。应区分终态内容错误与设备错误，统一诊断和 fallback；payload 已消费后不可盲目重试，需有重新取得数据的明确路径才允许重试。
- **[首阶段] pipeline/backend 清理短路**：`RenderPipelineBase.Dispose`、`RenderLifecycleBase.DisposeCoreOnce` 及部分派生资源清理在前一步抛错时可能跳过后续资源；状态也可能先标记为已释放。应让仍可执行的清理继续运行，并聚合/完整记录错误。
- **[首阶段] OpenGL 能力与描述符真实性**：`src/SilkEngine.Rendering/BuiltIn/OpenGLDevice.cs` 创建纹理时固定 RGBA8/Linear 等，`TextureColorSpace` 与 `MipCount` 等参数需落实或明确拒绝；请求并校验 OpenGL 3.3 Core，能力报告应来源于实际设备信息。
- **[首阶段] GL 错误与公开操作语义**：错误读取目前主要在纹理创建路径执行一次，可能误归因旧错误；需要可定位的 GL 错误诊断。`SetScissor` 目前只设置 scissor rect，缺少明确 enable/disable 契约；`SetScissorRect` 命令 ID 已存在但尚无对应命令结构/执行路径。实现完整效果或明确报告不支持，避免静默无效。
- **[首阶段] EngineHost 后端会话约束**：`EngineOptions.RenderBackend` 与静态 `Application.RenderBackend` 同时存在；需明确解析顺序并仅启动时解析一次。允许多个后端实现，但每进程只能选择一个实现、同一时刻只有一个活动后端；切换实现须退出进程。当前首阶段不承诺同进程重新启动全套静态引擎状态。

### 后续扩展与维护性候选项（先界定需求，避免首阶段膨胀）

- **命令契约与分发**：命令 ID、payload 长度与执行器目前在执行时才完整校验；生成的分发表按程序集产生，后端程序集新增命令可能需要自定义 `Dispatch` 才能执行。应明确跨程序集命令规则并增加早期校验。`RenderCommandKind` 中已有若干 pass/compute/copy 等 ID，但没有相应命令实现；不要把预留枚举误认为功能已支持。
- **uploader 注册与上传预算**：`RenderAssetBindingTable` 默认构造硬编码 Texture/Mesh/Shader uploader；`IAssetUploader` 为 internal；`AssetUploadScheduler` 按精确 CLR 类型匹配并在 switch 中估算纹理/网格字节。新增可渲染资产需避免多个 Core 位置重复硬编码，但扩展机制应另行确定。
- **pending 队列性能**：`AssetUploadScheduler` 使用 `List<AssetGuid>.Contains` 做线性查重，删除亦有线性搬移成本；保留 1000 draw/资产基线后再量测评估，不要凭假设替换数据结构。上传字节预算的判断允许队列首项单独超过预算；需确认是否符合大资产进度策略，再明确上限或分片行为。
- **绑定变化通知队列**：`RenderAssetBindingTable` 有 `_added` / `_removed` 队列和 `TryTakeAdded` / `TryTakeRemoved` 接口；静态检索当前未发现仓库内消费者。需确认外部契约是否需要它们；若无人使用，避免队列持续积累；若是公开扩展面，补充消费者契约。
- **帧快照与排序身份**：`SceneFrameSnapshot` 当前仅包含一个相机和网格 draw；`RenderItem` 与 `SceneMeshDraw` 使用的资源身份不同，BuiltIn 场景排序目前把材质/PSO 身份置为默认值。后续如需多相机、透明/多 pass 或材质分组，先统一 draw 项身份、生命周期与排序依据。
- **每 draw 状态提交成本**：OpenGL 路径每个 draw 会重复提交管线状态、纹理/几何绑定等；先收集 draw 数、状态变更数与耗时，再决定是否做状态缓存、排序、批处理或实例化。
- **全局状态与隔离性**：渲染路径读取 `Application` 静态配置、`Time` 与静态 `AssetRenderBridge`。这增加多宿主、离屏运行和独立测试的隔离成本；按实际需求逐步注入配置，不要首阶段大规模改全局设置。
- **资产卸载/重载语义需核实**：场景卸载、保留窗口、payload 一次性消费与渲染绑定释放之间可能存在组合问题；必须结合 `AssetRecordStore` 保留策略与 payload 生命周期验证，当前仅列为需要确认的风险，不认定为必现故障。
- **public API 与程序集身份**：`MaterialShaderLayout` 目前是 Core 的 public 类型。未来如要将 shader 策略迁至渲染后端程序集，先决定兼容 façade/type forwarding 或 breaking-change 策略。

### 建议路线图

1. **首阶段 OpenGL 稳健性 + 单活动后端**：处理常量区及帧异常复位、上传失败状态/诊断、pipeline/backend 尽力清理、OpenGL 3.3 Core 与纹理能力真实性、EngineHost 进程级会话门闩。每个源码切片通过 `dotnet build SilkEngine.slnx`；视觉改动只用文字说明，由用户审查。
2. **命令和资产扩展契约**：在需求明确后，统一命令生成/分发/载荷验证，明确 uploader 注册、类型匹配、预算与 payload 恢复语义。
3. **观测与性能维护**：先建立运行时指标或基准，再评估 pending 容器、状态缓存、排序、批处理/实例化；不先做无基线优化。
4. **绘制数据模型演进**：当业务确认多相机、透明、层过滤或多 pass 需求后，重新设计快照所有权、绘制项身份、排序键和 pass 语义；不提前引入完整 Frame Graph。
5. **第二后端验证**：OpenGL 稳定后另行确定目标平台和 API，单独定义能力映射及验收；仍保持每进程只运行一个实现、切换必须退出进程。

### 暂不实施

- 不新增测试工程或自动化测试；测试工作按用户批注继续暂缓。
- 当前不实现第二后端，不做多后端并行、跨后端资源共享或同进程热切换。
- 不实现多窗口、Frame Graph、多相机、多 pass、透明队列等未确认能力。
- 不在没有性能基线的情况下做大规模状态缓存、批处理或数据模型重写。

## PNG 解码

- `src/SilkEngine.Editor/Asset/Importing/Formats/Texture/Decoding/Png/PngChunk.cs`：当前只有单 chunk 256 MiB 上限，缺少 chunk 数量与总数据量上限；补充解码器硬化限制。

## 技术债

- `src/SilkEngine/Asset/Internal/Module/TextureJsonModule.cs` 使用 `ModuleInitializer` 注册转换器，触发 CA2255；如果后续有显式初始化入口，改为显式注册。
- `src/SilkEngine/Rendering/RenderPipelineBase.cs` 仍有两个 CS8618（`_backend`、`_bindings`）既有警告。

## 暂缓

- 多设备/第二渲染后端：当前无第二后端实现，暂不做相应防御。
- 音频：仓库中暂无 Audio/Sound/Wave/Ogg 实现。
