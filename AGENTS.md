# AGENTS.md

本文件为在本仓库工作的智能体提供当前代码库的事实性上下文。最新核对时间：2026-12-29。

所有结论以仓库现有文件为准：`SilkEngine.slnx`、各 `*.csproj`、`Directory.Build.props`、`src/SandBox/README.md`、`RULE.md`。**如与代码冲突，以代码为准。**

> `RULE.md` 与 `AGENTS.md` 为受保护文件。修改前需要用户当次、明确授权；明确授权时允许追加、修正已过时内容、修改新增部分或完整重写。授权不自动延续到下一次修改。

---

## 1. 技术栈与仓库约定

| 维度 | 当前事实 |
| --- | --- |
| 语言 / 运行时 | C# / .NET 10；测试与业务项目面向 `net10.0`，源生成器面向 `netstandard2.0` |
| 解决方案 | `SilkEngine.slnx`（`.slnx`，没有 `.sln`）；当前 6 个项目，含测试项目 |
| 编译设置 | `Nullable=enable`、`ImplicitUsings=enable` 在各项目配置；`Directory.Build.props` 全局设置 `AllowUnsafeBlocks=true`（不只渲染/生成项目） |
| 图形栈 | Silk.NET 2.23.0：OpenGL + Vulkan（`Silk.NET.Vulkan` / `.Extensions.KHR`）；OpenGL 是默认后端，Vulkan 是已有真实绘制能力的最小后端 |
| Shader | Editor 引用 YotsubaShader 1.1.4：`.yshader`（C# 风格源码）→ GLSL 330 + SPIR-V；运行时 OpenGL 用 GLSL、Vulkan 用预编译 SPIR-V |
| 日志 | log4net 3.6.0，仅 `SilkEngine` 项目引用 |
| 源生成 | Roslyn `Microsoft.CodeAnalysis.CSharp` 4.14.0 的 `IIncrementalGenerator` |
| 测试 | xUnit 2.9.3、Microsoft.NET.Test.Sdk 17.14.1、xunit.runner.visualstudio 3.1.5；2026-12-29 源码静态统计为 82 个 `[Fact]` + 3 个 `[Theory]`（6 个 `[InlineData]`，共 88 个展开 case） |
| 代码风格 | 按根 `.editorconfig`；注释规范见 `RULE.md` D12，防御性代码约束见 D13 |

仓库约定：

- 没有 `global.json`、`dotnet-tools.json`，未固定 SDK 小版本。
- `src/SilkEngine` 与 `src/SilkEngine.Rendering` 会把生成源码写到各自 `obj/generated/`；`SilkEngine.csproj` 还把生成代码镜像到仓库根 `Generated/`。`Generated/` 是构建产物，**不要手改或拷回 `src/`**。
- `src/SandBox` 的输出目录是 `src/SandBox/Build/<Configuration>/net10.0/`，不是默认 `bin/`。
- `Build/`、`bin/`、`obj/` 及 `*.g.cs` 被忽略；`docs/` 另有局部 `.gitignore`（根正文默认忽略，并有 `rendering/`、`architecture/` 等放行规则），不要假定其中文档会被 Git 跟踪。`tests/*` 默认被忽略，但 `tests/SilkEngine.Rendering.Tests/**` 已加入白名单；不要把“tests 全被忽略”当作事实。
- 源码资产 `src/SandBox/Assets/**/*.asset` 是持久 sidecar，应保留在源目录。当前有 20 个可导入主资产及 20 个 sidecar：scene 7、shader 4、material 3、texture 3、mesh 2、prefab 1；另有不进表的 `Cube.mtl`。

---

## 2. 项目与依赖关系

### 2.1 项目表

| 项目 | 路径 | 类型 / 框架 | ProjectReference / 包 | 说明 |
| --- | --- | --- | --- | --- |
| `SilkEngine.SourceGen` | `src/SilkEngine.SourceGen` | 类库 · `netstandard2.0` | Roslyn 4.14.0 | RenderCommand / MathValue 增量生成器 |
| `SilkEngine` | `src/SilkEngine` | 类库 · `net10.0` | `SilkEngine.SourceGen`（Analyzer）；log4net 3.6.0 | 框架层：资产契约/运行时、场景、帧输入/渲染契约、数学、基础设施 |
| `SilkEngine.Editor` | `src/SilkEngine.Editor` | 类库 · `net10.0` | `SilkEngine`；YotsubaShader Compiler/GlslSyntax/SpirvSyntax 1.1.4 | 资产扫描、六类导入器、sidecar、artifact、资产表、`.yshader` 编译 |
| `SilkEngine.Rendering` | `src/SilkEngine.Rendering` | 类库 · `net10.0` | `SilkEngine`；`SilkEngine.SourceGen`（Analyzer）；Silk.NET（OpenGL + Vulkan 2.23.0） | BuiltIn 管线、OpenGL/Vulkan 后端、具体 uploader/binding、呈现与图目标池 |
| `SandBox` | `src/SandBox` | 可执行 · `net10.0` | `SilkEngine.Rendering`、`SilkEngine`、`SilkEngine.Editor` | 示例/组合根、场景模式、probe 管线、parity/readback 夹具 |
| `SilkEngine.Rendering.Tests` | `tests/SilkEngine.Rendering.Tests` | 测试 · `net10.0`（`IsTestProject`） | `SilkEngine`、`SilkEngine.Rendering`、`SilkEngine.Editor` | xUnit 测试；也包含 FrameInput、相机选择、Yotsuba、Vulkan 实机与资产导入/生命周期测试 |

- **不存在 `SilkEngine.Asset` 项目**：资产模型、运行时和契约都在 `SilkEngine` 程序集；Editor 负责导入与编译 Shader 源。
- `SilkEngine.SourceGen` 只作为 Analyzer 被引用，不是运行时依赖。YotsubaShader 只被 Editor 引用；运行时和渲染程序集不依赖它。
- 当前 `InternalsVisibleTo`：
  - `SilkEngine` → `SilkEngine.Asset.Tests`（仅遗留名，对应项目不存在）、`SilkEngine.Editor`、`SilkEngine.Rendering`、`SilkEngine.Rendering.Tests`；
  - `SilkEngine.Rendering` → `SilkEngine.Rendering.Tests`，以及 **临时** `SandBox`（供 BuiltIn `AfterRecord`/readback/设备内部入口做 parity 夹具；源码注释标为临时，不要依赖）。
- 测试程序集设置了 `[assembly: CollectionBehavior(DisableTestParallelization = true)]`。资产生命周期测试访问进程级 `AssetSystemHost.Store`、静态通知队列，不要绕过这一约束并发运行。

依赖方向：

```text
SilkEngine.SourceGen (Analyzer)
      ^                       ^
SilkEngine (框架层) <──── SilkEngine.Editor (→ YotsubaShader)
      ^
SilkEngine.Rendering (OpenGL + Vulkan + BuiltIn)
      ^
SandBox (Exe) ──► SilkEngine.Editor、SilkEngine.Rendering、SilkEngine

SilkEngine.Rendering.Tests ──► SilkEngine、SilkEngine.Rendering、SilkEngine.Editor
```

---

## 3. 命名空间与源码布局

`SilkEngine`（根命名空间）是公开 API 表面，不是只能放组合根。公开场景/组件、资产运行时类型、数学值类型、日志门面等可在根命名空间；实现细节在功能命名空间。**以文件声明的 namespace 为准，不要只凭目录名推断。**

| 路径 | 主要 namespace | 职责 |
| --- | --- | --- |
| `src/SilkEngine/`（根文件） | `SilkEngine` | 公共 API：`EngineHost`/`EngineOptions`/`EngineApp`、`Application`、`Assets`、`Log`、`Time`、场景/组件、`Texture`/`Mesh`/`Material`/`Shader`/`Prefab`、数学类型 |
| `src/SilkEngine/Asset/` | `SilkEngine.Asset`、`.Abstractions`、`.DataStructure`、`.Payload` | 资产契约、持久 GUID（internal）、`AssetHandle`/`AssetHandleCodec`、表/目录、数据契约（`xxxData`）、CPU 载荷（`xxxPayload`） |
| `src/SilkEngine/Asset/Internal/` | `SilkEngine.Asset.Internal` | `AssetSystemHost`、`AssetPump`、`AssetDispatcher`、`AssetRecordStore`、`AssetResolver`、`AssetRenderBridge`、`AssetNotificationStore`；Serializer 在 `.Internal.Serializer` |
| `src/SilkEngine/Scenes/` | `SilkEngine`（公开类型）、`SilkEngine.Scenes`（内部） | 场景/组件、`SceneGraphValidator`、`AssetPinBinder`、`PrefabInstantiator`、`SceneRenderCollector`（现发布类型化帧输入）等 |
| `src/SilkEngine/Rendering/` | `SilkEngine.Rendering`、`.Assets`、`.Assets.RuntimeBinding`、`.Attributes`、`.Internal` | RHI/管线/Pass/图契约、`FrameInputs`、`FrameContext`、`FrameRecords`、`CameraCandidate`、`RenderAssetBindingTable`、`RenderBindingStore`、`AssetUploadScheduler`、通用 upload 接口 |
| `src/SilkEngine/Rendering/{Pipeline,RenderGraph,RenderCommands}/` | 仍是 `SilkEngine.Rendering` | 按职责组织文件，**不是** `.Pipeline` / `.RenderGraph` / `.RenderCommands` 子命名空间 |
| `src/SilkEngine.Rendering/BuiltIn/` | `SilkEngine.Rendering.BuiltIn` | `BuiltInPipeline`、`BuiltInPresentShader`、`OpenGLDevice`、`SilkOpenGLBackend`、`SrgbPresentProgram`、`BuiltInGraphResources`、`BuiltInPassIds`、`BuiltInRenderAssets`、`UnlitMeshProgram`（仅辅助，无生产调用方）等 |
| `src/SilkEngine.Rendering/Vulkan/` | `SilkEngine.Rendering.Vulkan` | `SilkVulkanBackend`（实际后端）、`VulkanEnvironmentProbe`/`VulkanSurfaceProbe`（internal，仅测试诊断） |
| `src/SilkEngine.Rendering/Assets/` | `SilkEngine.Rendering` | 具体 `Texture/Mesh/ShaderUploader/Binding`（internal） |
| `src/SilkEngine.Rendering/`（根文件） | `SilkEngine.Rendering` | `MaterialShaderLayout`、`ColorSpaceConversion`、`ForwardCameraSelection`、`SurfaceExtentPolicy`、`ShaderCompileSettings`、`ShaderCompileException` 等 |
| `src/SilkEngine/Infrastructure/` | `.Infrastructure.IO`、`.Serialization`、`.Logging` | `AtomicFile`、`ContentHash`、`PathUtil`、`JsonCodec`、`EngineJson`、日志基础设施 |
| `src/SilkEngine/Runtime/` | `.Runtime`、`.Runtime.Host` | 引擎线程、主循环、渲染线程、更新调度、主线程同步上下文 |
| `src/SilkEngine.Editor/Asset/` | `SilkEngine.Editor.Asset`、`.Abstractions`、`.Importing`、`.Sidecars`、`.Table` | `AssetEditor`、`AssetImportRequest/Report/Mode/Failure`、`ProjectLayout`、源导入器、sidecar、表写入 |
| `src/SilkEngine.Editor/Shaders/` | `SilkEngine.Editor.Shaders` | `YotsubaShaderCompiler`、`CompiledShader` |
| `src/SilkEngine.Editor/Asset/Importing/Formats/Shader/` | `...Formats.Shader` | 旧 `.shader` importer 与 `.yshader` importer |
| `src/SilkEngine.SourceGen/` | `SilkEngine.SourceGen.Rendering`、`.Mathematics`、`.Diagnostics` | `RenderCommandSourceGen`、`MathValueSourceGen` |
| `src/SandBox/` | `SandBox` | `Program.cs`、`ConsoleSetup.cs`、`Demo/`（场景 + 5 个 probe 管线 + parity 读取）、`Assets/` |
| `tests/SilkEngine.Rendering.Tests/` | `SilkEngine.Rendering.Tests.*` | 渲染/RHI、RenderGraph/Pass、FrameInput/相机选择、资产生命周期、Yotsuba/Vulkan、导入身份测试 |

补充：

- 运行时场景门面是 `public static class Scene`；场景资产类型是 `SceneAsset`。不要写 `SceneManager`。
- Prefab 导入器与 Scene 同目录、同 namespace；不要假设存在独立 Prefab 项目。
- **当前已删除/不应再引用的旧模型与 API**：`SceneFrameSnapshot`、`SceneCameraSnapshot`、`SceneMaterialSnapshot`、`SceneMeshDraw`、`FrameContext.Scene`、`AssetRef<T>`、`IAssetRef`、`LegacyDemoPipeline`、`VulkanClearBackend`、`FallbackTextureBinding`、`IRenderWindowHost`、`IRenderDeviceV2`、`IConstantBufferBindingDevice`、`RenderPipelineBase.BindingTable`、`RenderPipelineBase.RuntimeCache`、`RenderCapabilities`。
- `AssetGuid` 现在是 internal 持久身份；公开/跨模块资产引用使用 `AssetHandle` / `AssetHandle<T>`（见 6.5）。
- 旧 `UnlitMeshProgram` 仍存在但不是 BuiltIn 主路径；`ConstantArena` 只服务于它，不要把二者写入当前 BuiltIn 不变量。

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
dotnet run --project src/SandBox/SandBox.csproj --no-build -- --scene --backend vulkan --frames 5
```

- 解决方案当前包含 6 个项目，包括测试项目。
- 场景模式（`SandBoxMode`，共 5 个）：默认/`--scene`、`--scene-checks`、`--combined`、`--combined-switch`、`--combined-unload`（互斥；默认 Scene）。`--legacy-2d` 已删除，当前作为未知参数被忽略，走默认 Scene。
- 后端选择：`--backend opengl|vulkan`（默认 `opengl`）；对场景与 probe 均可用。Vulkan 无自动回退 OpenGL。
- Probe（彼此互斥）：`--clear-probe`、`--triangle-probe`、`--textured-triangle-probe`、`--input-probe`、`--offscreen-probe`；有 probe 时优先于场景模式。`--input-probe` 当前不可启动：`FogProbePipeline` 要求 `FogProbeInput`，但 `ConfigureFrameInputs` 注册/host 选项被注释，没有 producer *（用户批注：刻意为之，对应内容已废弃）*。
- `--parity-fixture` 在 BuiltIn 上挂 `AfterRecord`/readback；默认/`--scene` 下改加载 `Parity.scene`。`--parity-resize` 配合它使用。依赖临时 `InternalsVisibleTo SandBox`，仅日志输出 PASS/FAIL，不改变退出码。
- `--frames N` 必须为正数；省略 `--frames` 表示长期运行，`--frames 0` 或缺少值会报错。`EngineApp.Run` 只等 `Time.FrameIndex` 到 N，不保证第 N 帧已交换完成。
- 2026-12-29 源码静态统计：85 个测试方法（82 `[Fact]` + 3 `[Theory]`；6 个 `[InlineData]`），共 88 个展开 case；本次更新未运行构建或测试。完整构建的已知既有警告是 `TextureJsonModule` CA2255。
- 日志默认写控制台；`Log.EnableFileLog()` 会额外添加输出目录 `Log/Log<yyyy-MM-dd>.log`，**同时保留控制台**。SandBox 当前日志是控制台+文件双写，不是“引擎日志只进文件”。
- `SandBox` 的 `Assets/**/*` 以 `PreserveNewest` 复制到输出，但 `Assets/**/*.asset` 以 `Always` 复制，供发布后使用。

---

## 6. 当前渲染链路与不变量

### 6.1 帧输入、场景收集与线程协议

- 主线程在 `LateUpdate` 后调用 `Application.FrameInputLayout.Capture()`，发布类型化 `FrameInputs` 给渲染线程；`RenderThread` 调用 `pipeline.RecordFrame` 和 `backend.ExecuteFrame`。**最多一帧在途**。
- `EngineHost.Start` 创建 `FrameInputLayout` + `FrameInputRegistration`，先 `SceneRenderCollector.Register`，再调用 `pipeline.DeclareInputs(registration)`；之后布局冻结。`FrameInputRegistration.Register<T>` 注册单 producer，`Require<T>` 在启动时校验 producer；`FrameInputs.Read<T>()` 对未注册通道返回空 span；`FrameInputs` 没有公开写 API，数据只在交付帧内有效。
- `FrameContext` 只有 `Pipeline`、`FrameIndex`、`Inputs`，**没有 `Scene` 或 `SceneFrameSnapshot`**；类型化帧数据来自 `Inputs`（`FrameInputs`）。
- `SceneRenderCollector` 注册三个内置通道：`CameraCandidate`、`MeshFrameRecord`、`MaterialFrameRecord`。它遍历 active `SceneInstance` 中仍存在、`ActiveInHierarchy` 的实体，收集所有 enabled 且参数有效的 `Camera` 候选、enabled 且 Mesh 有效的 `MeshRenderer`、以及能解析的材质记录；**收集阶段不选相机、不排序、不剔除**。
- `CameraCandidate` 带 `View/VerticalFovDegrees/Near/Far/Priority`（Priority 来自 `Camera.Depth`）。`ForwardCameraSelection.Select` 选择 Priority 最大、并列取先遇到者；当前只有 BuiltIn 使用，BuiltIn 仍只渲染一个视图。
- `MeshFrameRecord`/`MaterialFrameRecord` 已改用 `AssetHandle`/`AssetHandle<T>`，不再用 `AssetGuid`。它们通常是反序列化得到的**非 owning**引用；真正保活是场景/Prefab pin 与 render pin。不要缓存帧记录，也不要用帧记录中的 handle 当持久所有权。
- `EngineOptions.ConfigureFrameInputs` 目前被注释，宿主没有公开注入自定义输入源；pipeline 可在自己的 `DeclareInputs` 中 `Register<T>`。`FogProbePipeline` 只 `Require<FogProbeInput>`，所以 `--input-probe` 当前启动失败。
- `RenderThread.Run` 顺序为 `PumpEvents → IsClosing 检查 → FramebufferSize/Resize → 取已发布 inputs → backend.PrepareAssets() → pipeline.RecordFrame → backend.ExecuteFrame`；仍在单帧完成后由主线程结束帧。

### 6.2 RHI、双后端与命令

- `IRenderDevice : IDisposable`；`IRenderSurface` 负责 `IsClosing`、`FramebufferSize`、`PumpEvents`、`Present`。`IRenderBackend` 暴露可空 `Device`/`Surface`、**非空 `Assets`**、`PrepareAssets()`、命令缓冲与 `ExecuteFrame`；`RenderBackendBase.ExecuteFrame` 只在队列成功后调用 `Surface?.Present()`。
- `IRenderDevice` 有 `RequiresSpirVShaders`（OpenGL 默认 false；Vulkan true）；`WaitIdle`；`SetScissor` 只在设备接口，无对应命令 struct；`Barrier` 仍是粗粒度。
- 资源描述：`ShaderDesc` 含 `VertexSource/FragmentSource`，可选 `VulkanSpirV`、`VertexEntry`、`FragmentEntry`、`LayoutId`、`ArtifactFingerprint`（旧双参构造仍可用）；`PipelineStateDesc` 含 `VertexLayout`（默认 `None`）与 `Target`（默认 0=窗口，Vulkan 用于选择 RenderPass 兼容目标）；`VertexLayout` 当前 `Position2`、`Position3Normal3UV2`、`None`；`TextureFormat` 有 `RGBA32`+`RGBA16F`。
- 现有 11 个 `[RenderCommand]` struct：SetPipeline/SetConstantBuffer/BindRenderTarget/SetViewport/BindVertexBuffer/BindIndexBuffer/BindTexture/ClearColor/ClearDepth/Draw/DrawIndexed。`BindVertexBufferCommand` 带 Layout；`Clear*Command` 自带目标绑定。`SetScissor`、`ResourceBarrier`、Blit、compute、copy、instancing、indirect 等只有枚举或设备方法，**没有命令 struct/executor**。没有 Blit RHI。
- 命令由 `SilkEngine.SourceGen` 从 `[RenderCommand]` 生成记录器/分发表；**不要手写 `Generated/` 或 `obj/generated/`**。`CommandQueue`/`CommandBufferStore` 的 arena、lease、提交/回滚机制保持原样；未知命令或执行异常让该帧失败，不重放已执行前缀、不调用 Present。
- **OpenGL（默认）**：`OpenGLDevice` 同时实现 device/surface；RenderTarget 仅 RGBA32、单采样、可选 24 位深度，按 ColorSpace 创建 RGBA8/SRGB8_ALPHA8；采样纹理仅 RGBA32、单 mip、Linear/ClampToEdge；GLSL 在渲染线程即时编译，忽略 SPIR-V/入口；顶点布局支持 Position2/32 B，不支持 `None`；`Barrier`/`WaitIdle` 为 `glFinish`；`SetScissor` 无自动 enable 状态管理。
- **Vulkan（真实最小后端）**：`SilkVulkanBackend`（内部设备类仍叫 `VulkanClearDevice`）用 Win32 surface，Vulkan 1.1，graphics+present 单队列、单 command buffer；交换链图像含 D32 深度；窗口格式选线性 UNORM（srgb nonlinear colorspace），最终 sRGB 由输出 shader 编码；buffer/texture/UBO/sampler descriptor、PSO（含 VertexLayout/None、depth、cull、blend）、Draw/DrawIndexed、scissor、离屏 RGBA32 linear/sRGB 或 **RGBA16F linear**、D32 深度、多 Pass FrameOps 重放与内部像素读回已实现。**仍缺** MRT、MSAA、compute、instancing、indirect、stencil、mipmap、独立 sampler/BindGroup；`Barrier()` 空操作、`WaitIdle()` 才 QueueWaitIdle；未启用 Vulkan 验证层；没有自动回退 OpenGL；`BindVertexBuffer` 不校验 layout/stride 与 PSO 匹配；窗口直绘仅在无离屏目标时使用只画最后 Draw 的快捷路径。
- `VulkanEnvironmentProbe`/`VulkanSurfaceProbe` 是 internal、仅测试的诊断；不是生产后端的初始化/回退步骤。`SurfaceExtentPolicy` 是 Vulkan swapchain/probe 使用的 internal 纯函数（drawable 0 → null；current=uint.Max → clamp，否则 current）。
- `RenderThread` 先对**所有**后端调 `PrepareAssets()`；资产表由后端构造并拥有（`SilkOpenGLBackend()`/`SilkVulkanBackend()` 在构造时 `BuiltInRenderAssets.CreateBindingTable()`），pipeline 不再创建/Drain/Dispose 绑定表。

### 6.3 Pipeline、Pass、RenderGraph

- `IRenderPipeline` 新增 `DeclareInputs(FrameInputRegistration)` 默认空方法；其余生命周期由 `RenderPipelineBase` 管理（owner 线程、状态机、command buffer 租/提交/回收）。`RenderPipelineBase` 不持有资产表/ShaderData。
- BuiltIn 默认注册 `Clear@100`、`Opaque@3000`、`Present@10000`（`AddPass` 默认 `canRemove=false`，默认 pass 不可 Remove，可 Replace/Move/AddPass）；`configurePasses` 只在初始化运行一次并 `Build()`。
- Pass 可拥有运行资源：`CompiledPassPlan` 实现 `IDisposable`，按逆序释放实现 `IDisposable` 的 pass；BuiltIn 在 `OnDisposeCore` 先释放 plan 再释放图目标池。Opaque/Present 的设备资源由各自 pass 管理（Present 的 `SrgbPresentProgram` 懒创建）。
- `RenderPipelineBuilder.Build` 按 OrderIndex 调每个 pass 的 `Configure` 编译；`FrameParameters` 仍要求恰好一个 producer、同类型、producer 顺序早于 consumer；BuiltIn 内置 pass 当前不使用 `FrameParameters`。
- `RenderGraphBuilder` 资源规则：`CreateTransient`/`Import`/`Read`/`Write`/`ReadWrite`，key 非空唯一；仅 transient RenderTarget 允许 0×0、仅 `Rgba8`（ColorTexture/RT）与 `Depth32`；sample count>0；Import 的 RenderHandle 必须有效。`Write` 默认 `DontCare`，`ReadWrite` 默认 `Load`。
- **`ReadLatestColor`**：按 `Configure` 声明顺序倒查最近一个 `Write/ReadWrite` 的 `ColorTexture`/`RenderTarget`，追加 `Read` 并返回 key；BuiltIn Present 使用它，因此不写死 SceneTarget。
- `RenderGraphCompiler` 仍校验 pass/资源/描述匹配；Imported 初始视为已初始化；`Load` 前必须初始化；`Clear`/`DontCare` 标记初始化；**纯 `Read` 禁止 `Clear`/`DontCare`**。`ReadWrite(Clear/DontCare)` 可先清后读写；`ReadWrite(Load)` 必须有前置初始化。
- **不自动操作**：`GraphLoadAction.Clear` 只是初始化标记，不自动清屏；`Read/Write` 不插 barrier；无别名/死代码消除/拓扑重排。Vulkan RenderPass 的 `LoadOp`/layout 转换是后端执行细节，不是 RenderGraph 同步。
- `RenderGraphRenderTargetPool` 仍只物化 **transient RenderTarget**：固定 `Linear + RGBA32 + HasDepth + SampleCount=1`；0×0 取 drawable；尺寸/描述变化重建；不在当前 plan 的 key 下一次 BeginFrame 清理；不物化 ColorTexture/DepthTexture/Import，无别名复用。`GraphPixelFormat` 仍只有 Rgba8/Depth32，**Vulkan RHI 的 RGBA16F 尚未进入图资源池/图枚举**。

### 6.4 BuiltIn、颜色、Shader 与呈现

- **BuiltIn Opaque 不再使用 `UnlitMeshProgram`/`ConstantArena`，也没有 unlit/默认材质 fallback**：它从 `FrameInputs` 读 `MeshFrameRecord`/`CameraCandidate`/`MaterialFrameRecord`；无 mesh 时直接返回；无有效相机时跳过全部 draw（Clear/Present 仍执行）；按 `ForwardCameraSelection` 选一个相机，按视图世界原点深度排序（同一 queue/默认 material handle，实际按 depth 近到远）。
- Opaque 每个 draw：`TryGetBinding<IMeshResource>(draw.Mesh)`、材质记录、`TryGetBinding<IShaderResource>(material.Shader)` 任一不存在就**跳过**；只有主纹理无效/未绑定时用 OpaquePass 自建的 1×1 白纹理；`tint=SrgbToLinear(BaseColor)`；每 slot 写 `CameraFrameConstants`(64 B) 与 `MeshDrawConstants`(80 B) UBO，绑定 0/2；PSO 用 `shaderBinding.GetPipelineState(device,target)`（`ShaderBinding` 为默认窗口创建默认 PSO，对非零 target 懒建并缓存一个离屏 PSO，新 target 替换旧缓存）。
- `MaterialShaderLayout` 仍是固定契约：`CameraFrame@0/64 B`、`MeshDraw@2/80 B`；材质只含 Shader handle、MainTexture handle、BaseColor，tint 走 draw 块，没有 per-material UBO。`MaterialShaderLayout` 的 namespace 是根 `SilkEngine.Rendering`，文件在 `src/SilkEngine.Rendering/MaterialShaderLayout.cs`。
- `ColorSpaceConversion.SrgbToLinear` 现在在根 `SilkEngine.Rendering`；SceneClearColor（0.10,0.12,0.16）与 BaseColor 进线性 SceneTarget 前在 CPU 转线性；sRGB 纹理采样在 GPU 解码；Present 在输出 shader 里按分段 sRGB 编码。**不依赖 `GL_FRAMEBUFFER_SRGB`**，Vulkan 生产 swapchain 为线性 UNORM，避免二次编码。
- Present 用 `BuiltInPresentShader` 内嵌 GLSL 330 + 预编码 SPIR-V（不是 Yotsuba/Library 产物），经 `SrgbPresentProgram` 的 6 顶点 Position2 全屏 quad、16 B `OutputParams` UBO@0、sampler0 绘制；PSO 无剔除/深度/混合；**输出 alpha 固定 1.0**。先 BindRenderTarget(Window=0) 再全屏 draw，最后 backend Present/SwapBuffers。不是 Blit；旧 `BuiltInGraphResources`/`BuiltInPassIds` 注释里的 “blit” 仍属旧注释。
- 旧 `.shader` 是 JSON 两段 GLSL，OpenGL 可直接编译；Vulkan 要求 SPIR-V。新 `.yshader` 是 C# 风格 Yotsuba 源码，**仅在 Editor 导入时**由 `YotsubaShaderCompiler`（Roslyn 内存编译 + Yotsuba 1.1.4）生成 GLSL 330 + SPIR-V + 入口名 + 指纹，写入 `ShaderData` artifact（SPIR-V 为 Base64 的 JSON 字段）；`LayoutId` 硬编码 `"yotsuba.mesh.pos3n3uv2.v1"`、不参与后端校验；`ArtifactFingerprint`/`CompilerVersion` 不在后端做兼容性校验。
- `ShaderUploader` 对 `RequiresSpirVShaders=true` 且无 `VulkanSpirV` 的 Shader 返回 **`Skipped`**（不创建 GPU 对象、移除 pending/pin、不计 Failed）；OpenGL 忽略 SPIR-V/入口，Vulkan 只消费 SPIR-V 与入口，不消费 GLSL。运行时没有 C#/GLSL→SPIR-V 编译器、验证层或完整 SPIR-V 校验。`ShaderUploader` 仍以固定材质布局/阶段 32 B 顶点布局创建默认 PSO；`ShaderBinding` 的离屏目标 PSO 需要目标兼容。
- 采样纹理在两个后端仍只支持 `RGBA32`、`MipCount==1`、Linear filter/ClampToEdge；OpenGL 不支持 RGBA16F RT，Vulkan 仅离屏 RT 支持 `RGBA16F+Linear`。`TextureData` 现在携带 Format/ColorSpace/MipCount 且由 uploader 传入 descriptor，但 `ExpectedPayloadBytes` 仍按 `W*H*4`；PNG/Texture importer 仍只产出 RGBA32 单 mip。
- `LegacyDemoPipeline`/`--legacy-2d` 已删除；`UnlitMeshProgram` 只保留为无生产调用方的 public 辅助类；`ConstantArena` 只被它使用。`BuiltInRenderAssets` 只装配 Texture/Mesh/Shader 三个 uploader；`IMaterialResource` 仅留接口（未使用）。

### 6.5 资产身份、引用、导入与源/库分离

- `AssetGuid` 是 internal 持久身份（sidecar/表中的 GUID 文本）；运行时引用用 `AssetHandle`（非 owning，`AssetHandle.Invalid` 为无效）与 `AssetHandle<T>`（typed，owning ticket 通过 `Assets.LoadHandle<T>`/`Clone`/render pin 取得）。非 owning 引用不保活、`Dispose` 无操作、`.Asset` 从当前 store 解析；owning ticket 才贡献引用计数。`AssetBase.AssetHandle` 是非 owning identity。`AssetHandleCodec` 负责 GUID 文本与 handle 互转/序列化。
- **`AssetRef<T>`/`IAssetRef` 已删除**；`MeshRenderer.Mesh/Material` 与 `Material.Shader/MainTexture` 都是 `AssetHandle<T>` 字段。`AssetPinBinder` 通过反射扫描组件（含 Transform）的 `AssetHandle` 字段，按 handle 去重，`AssetSystemHost.LoadHandle(handle)` 取 owning pin；Material 额外 pin Shader/MainTexture。`SerializationContext`/`AssetHandleCodec` 处理场景内 handle 的文本引用。
- `ProjectRoot` 是含 `Assets/` 的源项目根；`AssetImportRequest.LibraryRoot` 可另指定派生库根，默认 `<ProjectRoot>/Library`。库内为 `index.json` 与 `artifacts/`。sidecar 路径永远是 `sourcePath + ".asset"`，不随 `LibraryRoot` 移动；`SandBox` 源根从 `AppContext.BaseDirectory` 向上找同时含 `SandBox.csproj` 和 `Assets` 的目录，Library 在 `AppContext.BaseDirectory/Library`。
- 源内容/设置/importer 版本/Force/切换 LibraryRoot 重建库时，只要 sidecar 可读且 GUID 有效就复用原 GUID。**缺失 sidecar 视为新资产**；**已存在但非法/不可读/schema 不兼容的 sidecar 是失败**：`AssetImportPipeline.ReadExisting` 抛含 “identity” 的 `InvalidDataException`，不生成新 GUID、不覆盖旧 sidecar；Strict 该源进入 `AggregateException` 且不写表，BestEffort 继续其他源并可能写表。不要改回“警告后重建”。
- 仍存在身份缺口：源文件单独重命名/移动（sidecar 不跟随）会换 GUID；直接删除 sidecar 会换 GUID；没有通用 schema 迁移（当前失败；Texture v1 可读但重导会换新 GUID）；复制“源+sidecar”产生重复 GUID，Editor 非 Strict 仅告警保留第一条，没有自动重分配；运行时表固定非严格打开（重复第一条胜出），Strict 只是 Editor 侧。
- 导入器现为 `.png`、`.obj`、`.shader`、`.yshader`、`.material`、`.prefab`、`.scene`（两个 Shader 扩展名都映射为 Shader 类型、优先级 0）；`.yshader` 由 YotsubaShader 1.1.4 在 Editor 中内存编译，输出 GLSL/SPIR-V/入口/指纹/版本到 `ShaderData` artifact；运行时不调用 Yotsuba/Roslyn，probe 从 Library 读取已编译 `ShaderData`。Asset table header 的 Texture 字段已保留 Format/ColorSpace/MipCount。
- `AssetEditor` 默认 `BestEffort`，有 `Strict`/`Force`；旧报告/错误策略仍有缺口（详见 7）。`AssetImportPipeline` 先写 artifact 再写 sidecar，最后写 Library `index.json`（schema 2）。

### 6.6 资产生命周期、渲染绑定与释放

- **payload 随资产记录存活**：上传器只通过 `TryPeekPayload` 借用，不得缓存或释放；`AssetUploadScheduler` 上传成功后不 `Consume()`。只有记录真正移除时才释放 payload；上传失败/跳过、`TryReuse`/`TryReviveRetention` 仍可依赖 payload 在记录中。
- **render pin 只能在 retention 仍持有时取得**：`AssetLifetime.TryAddRenderTicket()` 同锁要求 `_removed==false && _retention!=0`；`AssetSystemHost.TryAcquireRenderPin<T>` 是入口；`AssetRenderBridge.TryAcquirePin(AssetHandle)` 只按 handle.Id 取 pin。普通调用方 ticket 走 `AddTicketCount`，不要混用。
- **渲染绑定表由后端拥有**：`BuiltInRenderAssets.CreateBindingTable()` 组合 `TextureUploader/MeshUploader/ShaderUploader`；`RenderAssetBindingTable` 以 `AssetHandle` 为键，`RenderBindingStore` 用 slot+generation 发布 `RenderHandle`；`RenderThread` 每帧在录制前 `backend.PrepareAssets()` → 各后端 `Assets.Drain(requireDevice)`；后端 Dispose 时 `Assets.Dispose(device)`。BuiltIn 不再 Drain/Dispose 表。`IRenderResourceTable` 是 public 契约（`TryGetBinding<T>(RenderHandle|AssetHandle)`、`IsValid`、计数、`TryTakeAdded/Removed`、`CollectBindings`，默认 `Drain/Dispose`）。
- `Drain` 顺序仍是 **RetentionReleased → Removed → Ready → UploadPending**；Ready 取 render pin，失败记 dropped；**成功上传保留 pin**；`Failed`/`Skipped`/retention release/removed/`Invalidate`/`Dispose` 释放 pin。`TryUpload` 抛异常时不 DropPin、不移 pending、不消费 payload，帧失败后下一帧重试；只有正常 `Failed`/`Skipped` 才移除 pending 并释放 pin。
- **无表级 fallback**：`RenderAssetBindingTable` 不再有共享白纹理或 `FallbackTextureBinding`；纹理/网格/Shader 上传失败只保持 unbound 并记失败/日志；Opaque 仅对缺主纹理且 Shader 已绑定的 draw 用自建白纹理；缺 Mesh/材质记录/Shader binding 直接跳过 draw，不回退 unlit/默认材质。`AssetUploadResult` 有 `Uploaded/Failed/Skipped`（Vulkan 无 SPIR-V 的 Shader 为 Skipped）。
- 上传预算：默认每帧 `MaxUploadsPerFrame=4`、`MaxUploadBytesPerFrame=16 MiB`；Shader 额外受 `ShaderCompileSettings.MaxCompilesPerFrame`（默认 1）限制；字节估算硬编码 Texture `W*H*4`、Mesh 顶点+索引、Shader/其他为 0；`bytes>0` 条件下单个超大首资产仍可越过预算。`Invalidate`/`TryTakeAdded/TryTakeRemoved` 目前仍无生产消费者。
- **通知队列仍是进程级静态单消费者**：`AssetRenderBridge` 现在不是静态 Instance（每表可持自己的 bridge，构造 `new AssetRenderBridge()`），但 `AssetNotificationStore` 是三个静态 `ConcurrentQueue<AssetHandle>`；同进程多个 backend/table 同时 Drain 仍会争抢通知。当前只支持一套主循环+一个活动后端/管线；不要把它当多后端并发安全结构。
- **Unload 语义**：非 owner 线程只对当前存在且仍持有 store retention 的记录入队，加载中或 retention 已释放时返回 false；不取消进行中的加载；`AssetPump` 忽略已入队 Unload 的返回值。`AssetPump` 是主线程每帧调用的泵，不是独立线程；每帧 `DrainDecoded → DrainCommands → Advance → Commit`。
- 测试/资产静态状态：`Store.Unload/Advance/Commit` 与 `AssetNotificationStore` 队列需清理；测试程序集禁止并行不可改回。

---

## 7. 已知缺口（截至 2026-12-29，避免误判为已修）

### 渲染 / 后端 / Shader

- OpenGL 仍是默认；Vulkan 已具备真实绘制但仍是受限最小实现：单队列/单 command buffer/单采样，无 MRT/MSAA/compute/instancing/indirect/stencil/mipmap/独立 sampler；`Barrier()` 为空操作、`WaitIdle()` 才 QueueWaitIdle；未启用 Vulkan 验证层；Win32 surface，无自动回退。**两后端尚未建立完整等价验收**：Vulkan 的窗口直绘快捷路径、缓冲校验、纹理默认色彩空间（OpenGL `CreateTexture(w,h,pixels)` 默认 Linear；Vulkan 默认 SRGB）等与 OpenGL 仍有差异。
- RenderGraph：只物化 transient RenderTarget，固定 Linear RGBA32+单采样+单颜色+可选深度；无自动 barrier、无 LoadAction 自动清屏、无资源别名；`ColorTexture`/`DepthTexture`/Import 不物化；**Vulkan RHI 的 RGBA16F 尚未进入 `GraphPixelFormat` 或池**。无自动 pass 重排（顺序由 OrderIndex 决定）。
- RHI 仍不是最终可移植契约：`ShaderDesc` 现在含 GLSL/SPIR-V/入口等，但 `LayoutId`/指纹/版本不被后端校验；`PipelineStateDesc` 的 cull/blend/depth 等仍是有限枚举；Vulkan 的 `BindVertexBuffer` 不校验 layout/stride 与 PSO；`SetScissor` 无命令 struct、OpenGL 无 scissor-test 自动状态；没有 Blit 命令，Present 是全屏 shader。
- BuiltIn 只渲染一个最高优先级的有效相机、一次不透明材质绘制；没有光照/光源/阴影/透明/后处理/剔除/LOD/实例化/MSAA；缺材质/Shader binding 的 draw 被跳过（没有 unlit/默认材质 fallback），仅缺主纹理用白纹理。`BuiltInPresentShader` 是内嵌 GLSL+SPIR-V，不是 Yotsuba/Library 产物；输出 alpha 固定 1。
- 纹理：两后端采样纹理仍只支持 RGBA32、单 mip；Vulkan 仅离屏 RT 支持 RGBA16F Linear、OpenGL 不支持；`TextureData.ExpectedPayloadBytes` 仍按 `W*H*4`（不按 Format/Mip）；PNG/Texture importer 仍只产出 RGBA32 单 mip；Mesh 仍仅 32 B 顶点布局可上传，无 Mesh fallback。
- 帧输入：`EngineOptions.ConfigureFrameInputs` 被注释，宿主没有项目注入 hook；`--input-probe` 的 `FogProbePipeline` 因 `FogProbeInput` 无 producer 启动即失败；自定义输入只能由 pipeline 在 `DeclareInputs` 自行 `Register`。`ForwardCameraSelection`/`FrameInputLayout`/`SceneRenderCollector` 是 internal，当前无公开的自定义 input 注册 helper。
- 旧 `UnlitMeshProgram` 仍是无生产调用方的辅助类（使用旧 GLSL/ConstantArena、默认 PSO 未传 VertexLayout，不配套当前 Vulkan 路径）；`LegacyDemoPipeline` 已删除。`BuiltInGraphResources`/`BuiltInPassIds` 的 “blit” 和 `MeshRenderer` 的 “invalid material default” 注释已过期，以代码为准。

### 资产、并发与校验

- `AssetDraft.Dispose` 在 `TakePayload()` 后仍可能再次释放已转交 payload；`PayloadLease.TryBorrow` 没有读侧租约；`AssetHandle<T>.Clone` 与 `Dispose` 并发仍缺少单一原子快照；`LoadHandleAsync` 仍在 await 后才获取 ticket，期间记录可能被卸载/删除。`AssetPump` 关停与迟到 `SubmitLoad`、owner 线程同步加载失败只给通用异常、整组 caller 取消后仍可能注册/保留资产等旧竞态需在并发改动前核对/修复。
- 通知队列是进程级静态单消费者（见 6.6）；`AssetSystemHost`、resolver、store、线程生命周期 CTS 等静态状态没有完整进程内复位，同进程重启/多后端独立运行不保证。
- 运行时读取资产表仍不重算 artifact SHA-256、不用表内 `Length` 复核；Editor/ArtifactStore 对已存在 artifact 主要校验存在/长度，`TextureData.ExpectedPayloadBytes` 仍按 RGBA32 固定 4 B/px，PNG decoder 的 CRC/Adler、部分 tRNS 等硬化与 OBJ 非有限数检查仍需按当前实现核对（相关修复在 2026-12-29 已部分推进，不要假定全完成）。
- `AssetEditor` 的 BestEffort/Strict 报告与错误契约仍有已知偏差（例如重复项/`TryCreateEntry=false` 计数、Strict 冲突异常类型与 AggregateException 约定）；`Force`/已有 artifact 去重不验证内容哈希；AssetGuid 的源文件移动/删除 sidecar/schema 迁移/重复 GUID 边界见 6.5。
- `docs/superpowers/evidence` 的进度文档可能在多次追加后自相矛盾；`docs/architecture/全项目架构与已有内容.md` 写于更早的源码版本，其渲染/测试/模式部分已落后；`docs/rendering/渲染架构与已有内容.md` 是本次核对后的渲染专题，冲突时仍以当前源码为准。根 `TODO.md`、旧 `SandBox README` 等也有过期条目。

---

## 8. 协作检查表

- 改动前先读相关源码与 csproj；依赖关系变更同步到 `SilkEngine.slnx` 和对应 `ProjectReference`/包引用。
- 新增 RenderCommand 或 MathValue 类型时改源生成器输入（`[RenderCommand]`/`[MathValue]` 结构），不要手改 `Generated/` 或 `obj/generated/`。
- 新增/修改管线先确认 `IRenderPipeline.DeclareInputs` 与 `FrameInputRegistration`；不要假设 `EngineOptions.ConfigureFrameInputs` 可用（当前被注释），自定义输入需在管线 `DeclareInputs` 中自行 `Register<T>`。
- 新增资产类型时同步检查：`AssetTypeIds`、`Asset/DataStructure/`、`Asset/Internal/Serializer/`、Editor 的 `IAssetImporter`/格式导入器/sidecar、资产表写入、`AssetSerializerRegistry`；渲染可绘制资产还要注册到 `BuiltInRenderAssets` 的 uploader 集合，并实现 `RuntimeBinding` 资源接口（或复用 `IMeshResource`/`ITextureResource`/`IShaderResource` 并在 BuiltIn 中消费）。
- 资产引用首选 `AssetHandle<T>`（非 owning 身份引用）与 `LoadHandle`/pin（owning ticket）；不要恢复 `AssetRef<T>`/`IAssetRef` 或公开 `AssetGuid` 字段作为渲染引用。渲染回调读取已绑定资源统一走 `IRenderResourceTable.TryGetBinding<T>(AssetHandle, ...)`；不要恢复表级白纹理 fallback。
- 修改 Shader 时区分旧 `.shader` 与 `.yshader`：`.yshader` 在 Editor 用 Yotsuba 编译，运行时只消费 GLSL（OpenGL）或 SPIR-V（Vulkan）；不要在运行时调用 Yotsuba/Roslyn，也不要在没有 SPIR-V 时让 Vulkan 静默回退。`BuiltInPresentShader` 是渲染器内嵌产物，不是 Yotsuba Library artifact。
- 源 sidecar 是资产身份权威载体：不要删除、覆盖或生成到构建目录；修 schema 迁移时先保留 GUID，不能把旧 schema 当损坏重建。修改 sidecar 后确认 `Assets/**/*.asset` 的 Always 复制规则仍生效；当前 20 个源 sidecar 的类型分布见第 1 节。
- 测试资产相关静态存储时清理 `Store.Unload/Advance/Commit` 和 `AssetNotificationStore` 队列；测试程序集禁止并行由 `AssemblyInfo.cs` 保证，不要改回并行。测试为 85 个方法/88 个展开 case（静态计数）；声称“通过”前必须实际运行。
- 文档/大范围检索用子代理；受保护文件（`RULE.md`、`AGENTS.md`）和 Git 命令按 `RULE.md` 先取得用户授权。渲染专题以 `docs/rendering/渲染架构与已有内容.md` 为当前入口，全项目总览/旧 spec/design/plan 不可直接当作实现事实。
