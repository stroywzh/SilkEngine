# AGENTS.md

本文件为在本仓库工作的智能体提供当前代码库的事实性上下文。最新核对时间：2026-12-20。

所有结论以仓库现有文件为准：`SilkEngine.slnx`、各 `*.csproj`、`Directory.Build.props`、`src/SandBox/README.md`、`RULE.md`。**如与代码冲突，以代码为准。**

> `RULE.md` 与 `AGENTS.md` 为受保护文件。修改前需要用户当次、明确授权；明确授权时允许追加、修正已过时内容、修改新增部分或完整重写。授权不自动延续到下一次修改。

---

## 1. 技术栈与仓库约定

| 维度 | 当前事实 |
| --- | --- |
| 语言 / 运行时 | C# / .NET 10；测试与业务项目面向 `net10.0`，源生成器面向 `netstandard2.0` |
| 解决方案 | `SilkEngine.slnx`（`.slnx`，没有 `.sln`）；当前 6 个项目，含测试项目 |
| 编译设置 | `Nullable=enable`、`ImplicitUsings=enable`；渲染项目与生成项目开启 `AllowUnsafeBlocks=true` |
| 图形栈 | Silk.NET 2.23.0（OpenGL）→ `SilkEngine.Rendering`；当前只有 OpenGL 实现 |
| 日志 | log4net 3.6.0，仅 `SilkEngine` 项目引用 |
| 源生成 | Roslyn `Microsoft.CodeAnalysis.CSharp` 4.14.0 的 `IIncrementalGenerator` |
| 测试 | xUnit 2.9.3、Microsoft.NET.Test.Sdk 17.14.1、xunit.runner.visualstudio 3.1.5；当前 47 个测试 |
| 代码风格 | 按根 `.editorconfig`；注释规范见 `RULE.md` D12，防御性代码约束见 D13 |

仓库约定：

- 没有 `global.json`、`dotnet-tools.json`，未固定 SDK 小版本。
- `src/SilkEngine` 与 `src/SilkEngine.Rendering` 会写出生成源码；`SilkEngine.csproj` 还把生成代码镜像到仓库根 `Generated/`。`Generated/` 是构建产物，**不要手改或拷回 `src/`**。
- `src/SandBox` 的输出目录是 `src/SandBox/Build/<Configuration>/net10.0/`，不是默认 `bin/`。
- `Build/`、`bin/`、`obj/`、`docs/` 及 `*.g.cs` 被忽略。`tests/*` 默认被忽略，但 `tests/SilkEngine.Rendering.Tests/**` 已通过负向白名单纳入；不要把“tests 全被忽略”当作事实。
- 源码资产 `src/SandBox/Assets/**/*.asset` 是持久 sidecar，应保留在源目录；它不进入 `.gitignore`。

---

## 2. 项目与依赖关系

### 2.1 项目表

| 项目 | 路径 | 类型 / 框架 | ProjectReference | 说明 |
| --- | --- | --- | --- | --- |
| `SilkEngine.SourceGen` | `src/SilkEngine.SourceGen` | 类库 · `netstandard2.0` | 无 | RenderCommand / MathValue 源生成器 |
| `SilkEngine` | `src/SilkEngine` | 类库 · `net10.0` | `SilkEngine.SourceGen`（Analyzer，`ReferenceOutputAssembly=false`） | 框架层：资产契约/运行时、场景、渲染契约与数学 |
| `SilkEngine.Editor` | `src/SilkEngine.Editor` | 类库 · `net10.0` | `SilkEngine` | 资产扫描、导入、sidecar、artifact 与资产表 |
| `SilkEngine.Rendering` | `src/SilkEngine.Rendering` | 类库 · `net10.0` | `SilkEngine`；`SilkEngine.SourceGen`（Analyzer） | OpenGL 后端与内置管线实现 |
| `SandBox` | `src/SandBox` | 可执行 · `net10.0` | `SilkEngine.Rendering`、`SilkEngine`、`SilkEngine.Editor` | 示例与组合根 |
| `SilkEngine.Rendering.Tests` | `tests/SilkEngine.Rendering.Tests` | 测试 · `net10.0`（`IsTestProject`） | `SilkEngine`、`SilkEngine.Rendering`、`SilkEngine.Editor` | xUnit 测试；也包含资产导入/生命周期测试 |

- **不存在 `SilkEngine.Asset` 项目**：资产模型、运行时和契约都在 `SilkEngine` 程序集；Editor 只负责导入和 sidecar。
- `SilkEngine.SourceGen` 只作为 Analyzer 被引用，不是运行时依赖。
- 当前 `InternalsVisibleTo`：
  - `SilkEngine` → `SilkEngine.Asset.Tests`（仅遗留名，对应项目不存在）、`SilkEngine.Editor`、`SilkEngine.Rendering`、`SilkEngine.Rendering.Tests`；
  - `SilkEngine.Rendering` → `SilkEngine.Rendering.Tests`。
- 测试程序集设置了 `[assembly: CollectionBehavior(DisableTestParallelization = true)]`。资产生命周期测试访问进程级 `AssetSystemHost.Store` 和静态通知队列，不要绕过这一约束并发运行。

依赖方向：

```text
SilkEngine.SourceGen (Analyzer)
      ^                       ^
SilkEngine (框架层) <──── SilkEngine.Editor
      ^
SilkEngine.Rendering (OpenGL)
      ^
SandBox (Exe) ──► SilkEngine.Editor、SilkEngine.Rendering、SilkEngine

SilkEngine.Rendering.Tests ──► SilkEngine、SilkEngine.Rendering、SilkEngine.Editor
```

---

## 3. 命名空间与源码布局

`SilkEngine`（根命名空间）是公开 API 表面，不是只能放组合根。公开场景/组件、资产运行时类型、数学值类型、日志门面等可在根命名空间；实现细节在功能命名空间。**以文件声明的 namespace 为准，不要只凭目录名推断。**

| 路径 | 主要 namespace | 职责 |
| --- | --- | --- |
| `src/SilkEngine/`（根文件） | `SilkEngine` | 公共 API：`EngineHost`、`EngineOptions`、`EngineApp`、`Application`、`Assets`、`Log`、`Time`、场景/组件、`Texture`/`Mesh`/`Material`/`Shader`/`Prefab`、数学类型 |
| `src/SilkEngine/Asset/` | `SilkEngine.Asset`、`.Abstractions`、`.DataStructure`、`.Payload` | 资产契约、GUID、表/目录、加载源、数据契约（`xxxData`）、CPU 载荷（`xxxPayload`） |
| `src/SilkEngine/Asset/Internal/` | `SilkEngine.Asset.Internal` | 资产运行时：`AssetSystemHost`、`AssetPump`、`AssetDispatcher`、`AssetRecordStore`、`AssetResolver`、`AssetRenderBridge`、`AssetNotificationStore`；Serializer 在 `.Internal.Serializer` |
| `src/SilkEngine/Scenes/` | `SilkEngine`（公开类型）、`SilkEngine.Scenes`（内部） | 场景/组件、`SceneGraphValidator`、`AssetPinBinder`、`PrefabInstantiator`、`SceneRenderCollector` 等 |
| `src/SilkEngine/Rendering/` | `SilkEngine.Rendering`、`.Assets`、`.Attributes`、`.Internal` | 渲染契约：`IRenderDevice`、`IRenderSurface`、`IRenderBackend`、`IRenderPipeline`、`IRenderPass`、`RenderPassContext`、`RenderGraphBuilder/Plan`、`IRenderGraphResourceResolver`、`RenderGraphRenderTargetPool`、命令结构 |
| `src/SilkEngine/Rendering/{Pipeline,RenderGraph,RenderCommands}/` | 仍是 `SilkEngine.Rendering` | 按职责组织文件，**不是** `.Pipeline` / `.RenderGraph` / `.RenderCommands` 子命名空间 |
| `src/SilkEngine.Rendering/BuiltIn/` | `SilkEngine.Rendering.BuiltIn` | `BuiltInPipeline`、`LegacyDemoPipeline`、`OpenGLDevice`、`SrgbPresentProgram`、`BuiltInGraphResources`、`BuiltInPassIds`、`MaterialShaderLayout`、`UnlitMeshProgram` 等 |
| `src/SilkEngine.Rendering/Assets/Formats/Shader/` | `SilkEngine.Rendering.Assets` | `ShaderUploader`、`ShaderBinding` 等渲染侧实现 |
| `src/SilkEngine.Rendering/Constants/` | 根 `SilkEngine.Rendering` | 常量区等实现；不要按目录名猜 namespace |
| `src/SilkEngine/Infrastructure/` | `.Infrastructure.IO`、`.Serialization`、`.Logging` | `AtomicFile`、`ContentHash`、`PathUtil`、`JsonCodec`、`EngineJson`、日志基础设施 |
| `src/SilkEngine/Runtime/` | `.Runtime`、`.Runtime.Host` | 引擎线程、主循环、渲染线程、更新调度 |
| `src/SilkEngine.Editor/Asset/` | `SilkEngine.Editor.Asset`、`.Abstractions`、`.Importing`、`.Sidecars`、`.Table` | `AssetEditor`、`AssetImportRequest/Report/Mode/Failure`、`ProjectLayout`、六类导入器、sidecar、表写入 |
| `src/SilkEngine.SourceGen/` | `SilkEngine.SourceGen.Rendering`、`.Mathematics`、`.Diagnostics` | `RenderCommandSourceGen`、`MathValueSourceGen` |
| `src/SandBox/` | `SandBox` | `Program.cs`、`ConsoleSetup.cs`、`Demo/`、`Assets/`（含源 sidecar） |
| `tests/SilkEngine.Rendering.Tests/` | `SilkEngine.Rendering.Tests.*` | 渲染、RenderGraph、资产生命周期、上传调度、颜色转换、资产导入身份测试 |

补充：

- 运行时场景门面是 `public static class Scene`；场景资产类型是 `SceneAsset`。不要写 `SceneManager`。
- Prefab 导入器目前与 Scene 同目录、同 namespace；不要假设存在独立 Prefab 项目。
- 已删除的旧 API 不要引用：`IRenderDeviceV2`、`IConstantBufferBindingDevice`、`FrameContext.ConstantBufferDevice`、`IRenderWindowHost`、`RenderPipelineBase.BindingTable`、`RenderPipelineBase.RuntimeCache`、`RenderCapabilities`。

---

## 4. 项目约束（以 `RULE.md` 原文为准）

- **授权**：所有授权仅对当次操作有效；受保护文件为 `RULE.md` 和 `AGENTS.md`；明确授权时才可追加、修正过时内容、修改新增部分或完整重写。
- **批量审批**：修改 3 个及以上代码文件，或修改与代码紧密相关的配置/资源文件前，需要用户明确授权。
- **Git / 工作区**：`git` 命令需先询问用户；未经允许不得查看或修改工作目录之外的内容。
- **文档/大范围检索**：编写文档或进行代码库大范围检索时使用子代理。
- **设计与架构**：组合优于继承、优先接口；减少调用方负担；反射/`dynamic` 只允许有限、低频使用。
- **测试边界**：不得为了通过测试给业务/框架层新增公开 API、属性、方法或字段。
- **注释（D12）**：越短越好；public 成员写调用方契约，不写内部实现机制；`protected override` 用 `/// <inheritdoc/>`；禁止写任务/提案编号；只改注释不得改行为/签名。
- **防御（D13）**：只在真实边界做校验；内部不变量直接失败，不吞异常、不静默回退；白名单 fallback 必须记录原因；`TryXxx` 空值契约使用 `[MaybeNullWhen(false)]`。
- **命名**：序列化数据契约 `xxxData` 放 `Asset/DataStructure/`；CPU 载荷 `xxxPayload`；导入 sidecar `xxxSidecar`。
- **设计文档**：未经用户要求，不把 `spec` / `design` / `plan` 文档提交到 Git。

---

## 5. 常用构建、运行、测试命令

在仓库根目录 `E:\CSharp\SilkEngine` 执行。当前环境建议关闭 MSBuild 节点复用，避免测试/管道场景挂起：

```powershell
$env:MSBUILDDISABLENODEREUSE='1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
dotnet build SilkEngine.slnx --no-restore --nologo -v:minimal -m:1
dotnet test tests/SilkEngine.Rendering.Tests/SilkEngine.Rendering.Tests.csproj --no-build --no-restore --nologo -v:minimal -m:1
dotnet run --project src/SandBox/SandBox.csproj --no-build -- --frames 3
```

- 解决方案当前包含 6 个项目，包括测试项目。
- SandBox 模式：`--scene`、`--scene-checks`、`--legacy-2d`、`--combined`、`--combined-switch`、`--combined-unload`（互斥；默认 Scene）。
- `--frames N` 必须为正数；省略 `--frames` 表示长期运行，`--frames 0` 或缺少值会报错。
- 2026-12-20 本地核对：47 个测试通过；Debug/Release 运行 SandBox 时均为 `13 scanned, 0 imported, 13 up to date`，两边资产表 GUID 一致并等于源 sidecar。完整构建会看到既有的 `TextureJsonModule` CA2255 警告。
- 日志写入输出目录的 `Log/Log<yyyy-MM-dd>.log`；控制台只保留横幅和里程碑行。
- SandBox 的 `Assets/**/*` 以 `PreserveNewest` 复制到输出，但 `Assets/**/*.asset` 以 `Always` 复制，供发布后 fallback 使用。

---

## 6. 当前渲染链路与不变量

### 6.1 RHI、命令和 pass

- `IRenderDevice : IDisposable`。常量缓冲绑定、buffer/texture/shader/pipeline、RenderTarget 操作都是直接能力，不再拆“可选能力接口”。
- `IRenderSurface` 负责 `IsClosing`、`FramebufferSize`、`PumpEvents`、`Present`；`IRenderBackend` 的 `Device`、`Surface` 可空。`OpenGLDevice` 同时实现 device 与 surface。`CommandQueue.ExecuteFrame` 末尾调用 `Surface?.Present()`（OpenGL 是 SwapBuffers）。
- RenderTarget RHI：`CreateRenderTarget(in RenderTargetDesc)`、`DestroyRenderTarget`、`GetRenderTargetColorTexture`（借用颜色纹理视图）、`BindRenderTarget`、`UnbindRenderTarget`。`RenderTargetDesc` 含宽高、颜色格式/空间、`HasDepth`、`SampleCount`。OpenGL 目前只支持 RGBA32、单采样、可选 24 位深度，按 ColorSpace 创建 RGBA8/SRGB8_ALPHA8 并检查 FBO 完整性。
- **没有 RenderTarget Blit 命令或 `BlitRenderTarget` RHI 方法**。`BindRenderTargetCommand`（`RenderCommandKind.BindRenderTarget = 24`）用于后续绘制前显式绑定目标；`ClearColorCommand`、`ClearDepthCommand` 也各自带目标并先绑定再清屏。
- `IRenderPass` 有 `Configure` / `Execute`；`RenderPipelineBuilder` 校验并构建 pass 计划，`CompiledPassPlan` 按 pass 顺序录制并按帧清理参数。`BuiltInPipeline` 默认注册 Clear(100)、Opaque(3000)、Present(10000)；构造回调可以 Add/Replace/Move/Remove，但默认 pass 不可移除。
- 生成命令由 `SilkEngine.SourceGen` 产出；新增 `[RenderCommand]` 结构时不要手写 `Generated/` 结果。

### 6.2 RenderGraph 与默认场景渲染

- RenderGraph 已不只是逻辑层：`RenderGraphBuilder` 登记资源、Read/Write/ReadWrite、Import、LoadAction 并校验；`RenderPassContext.GetRenderTarget(key)` / `GetTexture(key)` 返回当前帧的 graph 资源。
- `GraphResourceHandle` 仍是帧内逻辑身份。`Read` / `Write` 不自动生成 GPU barrier；`LoadAction` 是声明/校验，不会自动清屏——BuiltIn 的 Clear pass 自己录制清屏。
- `RenderGraphRenderTargetPool`（internal）只物化 **transient `GraphResourceKind.RenderTarget`** 为设备目标：当前一律 `Linear` + `RGBA32` + depth + 单采样；0×0 跟随 drawable 尺寸；描述/尺寸变化会重建，帧间清理不再使用的目标并释放。`ColorTexture` / `DepthTexture` / imported handle 不会自动物化；没有资源别名复用。
- 默认 BuiltIn 图：`BuiltInGraphResources.SceneTarget` 是 drawable 尺寸的 RGBA8 颜色 + 深度目标。Clear 写 `SceneTarget`（`SceneClearColor` 从 sRGB 显示值转为线性后清屏），Opaque 读写该目标，Present 读目标并输出到窗口。
- **源码中仍有把 Present 描述为 “blit” 的旧注释**（如 `BuiltInGraphResources`、`BuiltInPassIds`）；实际不是 Blit，以 `SrgbPresentProgram` 的现状为准。

### 6.3 颜色管线

- SRGB 纹理以 `SRGB8_ALPHA8` 上传/采样并在 GPU 上解码为线性；线性纹理保持 RGBA8。
- 场景目标与 Legacy 2D 都是**线性** RGBA8 目标。`SceneClearColor`、材质 `BaseColor`（`MaterialData` 与导入 artifact 按 sRGB 显示值约定）和 Legacy 动态清屏色在进入线性目标前通过 `ColorSpaceConversion.SrgbToLinear` 转换；`UnlitMeshProgram.RecordDraw/RecordMaterialDraw` 的 tint 参数约定为线性值。
- Present 不用 sRGB render target、不依赖 `GL_FRAMEBUFFER_SRGB`：先 `BindRenderTarget(Window=0)`、设置全视口，再用 `SrgbPresentProgram` 的全屏着色器采样线性 Scene 目标并按分段 sRGB 公式编码写入窗口。Legacy 2D 使用同一呈现程序。
- 当前环境是 OpenGL 3.3，GL 4.4 之前的 sRGB blit 规则不同；不要改回靠 `glBlitFramebuffer` 或 `GL_FRAMEBUFFER_SRGB` 做最终编码。
- `OpenGLDevice.CreateTexture(in TextureDesc)` 仅支持 RGBA32、`MipCount == 1`，颜色空间决定内部格式；`Barrier()` 是 `glFinish` 兜底。
- `RenderAssetBindingTable` 现在由每个 pipeline 通过 `BuiltInRenderAssets.CreateBindingTable()` 自行创建、`Drain`、`Dispose`；`RenderPipelineBase` 不持有。上传器集合由 `SilkEngine.Rendering` 显式装配，核心 `SilkEngine` 只保留 `IShaderBinding` 等契约；`MaterialShaderLayout` 在 `BuiltIn`，`ShaderUploader`/`ShaderBinding` 在 `Rendering.Assets`。
- `IRuntimeBinding.BindingType` 已删除；绑定匹配用类型判断。`IAssetUploadHost` 是 internal。

### 6.4 资产身份、导入与源/库分离

- `ProjectRoot` 是含 `Assets/` 的源项目根；`AssetImportRequest.LibraryRoot` 可另指定派生库根，默认 `<ProjectRoot>/Library`。库内为 `index.json` 与 `artifacts/`。
- sidecar 路径永远是 `sourcePath + ".asset"`，不随 `LibraryRoot` 移动。源内容变化、设置变化、Importer 版本变化、Force 重导入、切换 LibraryRoot 重建库时，只要 sidecar 可读且 GUID 有效就复用原 GUID。
- SandBox 的 `Program.cs` 从 `AppContext.BaseDirectory` 向上查找含 `SandBox.csproj` 的目录作为 `ProjectRoot`，并以 `AppContext.BaseDirectory/Library` 为 `LibraryRoot`；`src/SandBox/Assets/` 下已有 13 个源 sidecar。无参 `AssetEditor.Import()` 仍按输出/工作目录查找项目根；需要源/库分离的调用方必须显式使用 `AssetImportRequest`。
- **缺失 sidecar 视为新资产**，可生成新 GUID。**已存在但非法/不可读/schema 不兼容的 sidecar 是失败**：`AssetImportPipeline.ReadExisting` 抛出含 “identity” 的 `InvalidDataException`，不生成新 GUID、不覆盖旧 sidecar；Strict 模式该源进入 `AggregateException` 且不写表，BestEffort 继续其他源并可能写表。不要改回“警告后重建”。
- 仍存在的身份缺口：源文件单独重命名/移动（sidecar 没跟着改路径）会换新 GUID；直接删除 sidecar 会换新 GUID；schema 迁移尚未实现（现在会失败）；复制“源 + sidecar”产生重复 GUID，Editor 目前只在非 Strict 下告警并保留第一条，没有自动分配新 ID。
- 资产表在运行时固定非严格打开：重复 GUID/路径会“第一项胜出”，Strict 只属于 Editor 侧。`AssetGuid` 的文档现在不再承诺源文件移动后保留身份。

### 6.5 资产生命周期不变量

- **payload 随资产记录存活**：上传器只借用，不得缓存或释放；`AssetUploadScheduler` 上传结束后不 `Consume()`。记录真正移除时才释放 payload。不要为了省内存上传后消费，否则 `TryReuse`/`TryReviveRetention` 复用旧记录时无法重新上传。
- **渲染 pin 只能在 retention 仍持有时取得**：`AssetLifetime.TryAddRenderTicket()` 同锁检查 `_removed` 与 `_retention != 0`；`AssetSystemHost.TryAcquireRenderPin<T>` 是渲染侧入口，`AssetRenderBridge.TryAcquirePin` 转发。普通调用方 ticket 仍走 `AddTicketCount`，不要混用。
- **过期 Ready 丢弃**：Load→Unload 同帧时旧 Ready 不能再 pin；`RenderAssetBindingTable.AdoptReady` 通过 `TryAcquirePin` 校验，`DrainRemoved(device)` 清理已移除记录的 fallback 等绑定。
- **上传异常保留 pending/pin/payload**：`TryUpload` 抛异常时不 `DropPin`、不移除 pending、不消费 payload，异常交给渲染线程，下一帧重试。只有 uploader 正常返回 `Failed` 才走失败记录、pin 释放与 Texture fallback。
- **`Unload` 语义**：非 owner 线程只对“当前存在且仍持有 store retention”的记录入队，加载中或 retention 已释放时返回 `false`；它不取消进行中的加载。`AssetPump` 会忽略已入队 Unload 的返回值。
- `AssetNotificationStore` 的 Ready / RetentionReleased / Removed 队列和 `AssetRenderBridge` 是进程级单消费者：同一进程同时让多个 pipeline `Drain` 会把通知误分发；当前 SandBox 只运行一个 pipeline。`RenderAssetBindingTable` 只有 BuiltIn/Legacy 使用，`Invalidate` / `TryTakeAdded/TryTakeRemoved` 尚未被生产链路使用。
- `ConstantArena` 已按帧分块（`Write<T>` 返回 `ConstantRange`）；`UnlitMeshProgram` 的 Begin/EndFrame 和 BuiltIn 的录制在异常后会复位帧状态。

---

## 7. 已知缺口（截至 2026-12-20，避免误判为已修）

### 渲染 / RHI

- RHI 仍不是 Vulkan/D3D 可直接实现的最终契约：`ShaderDesc` 是两段 GLSL 源串，`PipelineStateDesc` / `ConstantBlockDesc` 偏 GL 模型，`VertexLayout` 是固定枚举（`Position2` 与 `Position3Normal3UV2`，后者 32 B），`Barrier` 没有逐资源描述；`OpenGLDevice` 的 `glFinish` 只是兜底。当前只有一个后端实现。
- RenderGraph：只物化 transient RenderTarget，没有自动 barrier、没有从 LoadAction 自动清屏、没有资源别名；`ColorTexture`/`DepthTexture`/imported handles 不会自动物化；目标当前固定 Linear RGBA32、单采样、单颜色附件 + 可选深度。
- `CreateTexture(in TextureDesc)` 只支持 RGBA32、单 mip；Mesh 上传只在 stride 32 布局上成功且没有 Mesh fallback；Shader 上传仍偏固定材质布局/固定 pipeline 状态。上传字节预算按类型硬编码，Shader/自定义上传器估算为 0，单个资产仍可超过 `MaxUploadBytesPerFrame`。
- 2026-12-20 只读审查发现、尚未修复的资产并发/所有权问题：`AssetPump` 关停与迟到 `SubmitLoad` 的竞态可让请求永久挂起；主线程同步加载失败会丢失真实异常原因；异步取消后仍可能注册/保留资产；`LoadHandleAsync` 在 await 之后才取得 ticket；`AssetHandle<T>.Clone` 与 `Dispose` 并发可返回空壳有效句柄；`AssetDraft` 在 `TakePayload` 后再次 Dispose 仍会释放已转交 payload；上传失败报告可能先 `DropPin` 再抛异常，留下无 pin 的 pending；`PayloadLease.TryBorrow` 没有读侧租约。
- 2026-12-20 只读审查发现、尚未修复的资产数据校验问题：artifact 的 SHA-256 和表中 `Length` 未在运行时复核，Editor 去重/Force 也不验证已有 artifact；`TextureData` 忽略 `MipCount`/`Format` 且可能在大尺寸下先分配后比较长度；Editor 报告会漏计 `TryCreateEntry=false`/重复项，Strict 冲突路径不符合 `AggregateException` 契约；PNG 的 RGB/Gray `tRNS`、CRC/Adler 校验，以及 OBJ 的非有限浮点仍待补。

### 资产身份与全局状态

- 同进程重启仍不保证：`AssetSystemHost.Initialized` 与 resolver catalog 等静态状态没有完整复位；`AssetSystemHost.Store`、通知队列也是进程级。
- 资产 GUID 仅做到“源目录 sidecar 持久化 + 损坏 sidecar 不静默替换”；源文件单独移动/重命名、删除 sidecar、schema 迁移、重复 GUID 仍未解决。
- `TODO.md` 的旧章节可能包含已过期描述；核对待办前先看源码与本文。

---

## 8. 协作检查表

- 改动前先读相关源码与 csproj；依赖关系变更同步到 `SilkEngine.slnx` 和对应 `ProjectReference`。
- 新增 RenderCommand 或 MathValue 类型时改源生成器输入，不要手改 `Generated/`。
- 新增资产类型时同步检查：`AssetTypeIds`、`Asset/DataStructure/`、`Asset/Internal/Serializer/`、Editor 的 `IAssetImporter`/格式导入器/sidecar、资产表写入和 `AssetSerializerRegistry`；同时确认 `IAssetUploader` 是否需要新的上传器。
- 源 sidecar 是资产身份的权威载体：不要删除、覆盖或生成到构建目录；修 schema 迁移时应先保留 GUID，不能把旧 schema 当作损坏重建。修改 sidecar 后确认 `Assets/**/*.asset` 的 Always 复制规则仍生效。
- 测试资产相关静态存储时必须清理：`Store.Unload`、`Store.Advance`、`Store.Commit`，并清空 `AssetNotificationStore` 队列；测试程序集禁止并行是由 `AssemblyInfo.cs` 保证的，不要改回并行。
- 文档/大范围检索用子代理；受保护文件和 Git 命令按 `RULE.md` 先取得用户授权。
