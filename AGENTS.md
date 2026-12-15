# AGENTS.md

本文件给在本仓库工作的智能体提供当前代码库的事实性上下文。最新核对时间：2026-12-15。

所有结论以仓库现有文件为准：`SilkEngine.slnx`、各 `*.csproj`、`Directory.Build.props`、`src/SandBox/README.md`、`RULE.md`。**如与代码冲突，以代码为准。**

> `AGENTS.md` 与 [`RULE.md`](RULE.md) 均为受保护文件，修改规则见下文「项目约束」。  
> 本节及以下内容已按 2026-12-15 的代码结构重写；历史文档中关于 `Core`、`Scripting`、`SilkEngine.Asset` 项目、`SceneManager` 等描述均已过时。

---

## 1. 项目技术栈

| 维度 | 内容 | 依据 |
| --- | --- | --- |
| 语言 / 运行时 | C# / .NET 10，目标框架 `net10.0`；源生成器项目为 `netstandard2.0` | 各 `.csproj` 的 `<TargetFramework>` |
| 项目 SDK | `Microsoft.NET.Sdk`（全部项目） | `.csproj` 的 `<Project Sdk="...">` |
| 解决方案 | `SilkEngine.slnx`（**.slnx 格式，仓库内没有 `.sln`**） | 仓库根目录 |
| 编译开关 | `Nullable=enable`、`AllowUnsafeBlocks=true`；`ImplicitUsings=enable` 在各 `.csproj` 中声明 | `Directory.Build.props`、`.csproj` |
| 图形栈 | Silk.NET 2.23.0（`Silk.NET`、`Silk.NET.Core`、`Silk.NET.OpenGL`）→ OpenGL 后端 | `src/SilkEngine.Rendering/SilkEngine.Rendering.csproj` |
| 日志 | log4net 3.6.0，仅 `SilkEngine` 项目引用 | `src/SilkEngine/SilkEngine.csproj` |
| 源生成 | Roslyn `Microsoft.CodeAnalysis.CSharp` 4.14.0、`Microsoft.CodeAnalysis.Analyzers` 3.11.0、`Microsoft.Bcl.HashCode` 1.1.1；`IIncrementalGenerator` | `src/SilkEngine.SourceGen/SilkEngine.SourceGen.csproj` |
| 测试 | 当前没有测试项目；`tests/` 被 `.gitignore` 忽略，`SilkEngine.slnx` 中测试项目已注释 | 仓库根目录、`.gitignore` |
| 代码风格 | 根 `.editorconfig`：4 空格缩进、CRLF、UTF-8、不修剪行尾空格 | 仓库根 `.editorconfig` |
| 本机 SDK | `dotnet --version` 实测为 10.0.405；仓库未固定 SDK 版本 | 生成本文件时实测 |

配置约定：

- 无 `global.json`、无 `.config/dotnet-tools.json`，未锁定 SDK 小版本、未声明本地工具。
- `src/SilkEngine` 与 `src/SilkEngine.Rendering` 打开 `EmitCompilerGeneratedFiles`，生成代码输出到各自 `obj/generated`；`SilkEngine.csproj` 还会在 `Build` 后把生成代码镜像到仓库根 `Generated/`（见其 `MirrorGeneratedSourcesForReview` Target）。`Generated/` 是构建产物，不要手改，也不要拷回 `src/`（csproj 注释说明重复包含会导致 `CS0121`）。
- `src/SandBox` 使用 `OutputPath` 重定义，实际输出位于 `src/SandBox/Build/<Configuration>/net10.0/`，不是默认 `bin/`。
- `.gitignore` 忽略 `tests/`、`docs/`、`*.g.cs`、`[Bb]uild/`。

---

## 2. 项目与依赖关系

### 2.1 项目表（以 `ProjectReference` / `PackageReference` 为准）

| 项目 | 路径 | 类型 / 目标框架 | ProjectReference | PackageReference |
| --- | --- | --- | --- | --- |
| `SilkEngine.SourceGen` | `src/SilkEngine.SourceGen` | 类库 · `netstandard2.0` · Roslyn 源生成器 | 无 | `Microsoft.CodeAnalysis.CSharp` 4.14.0；`Microsoft.CodeAnalysis.Analyzers` 3.11.0（`PrivateAssets=all`）；`Microsoft.Bcl.HashCode` 1.1.1（`PrivateAssets=all`） |
| `SilkEngine` | `src/SilkEngine` | 类库 · `net10.0` · **框架层**（含资产、场景、渲染契约） | `SilkEngine.SourceGen`（Analyzer，`ReferenceOutputAssembly=false`） | `log4net` 3.6.0 |
| `SilkEngine.Editor` | `src/SilkEngine.Editor` | 类库 · `net10.0` · **资产导入/编辑器侧管线** | `SilkEngine` | 无 |
| `SilkEngine.Rendering` | `src/SilkEngine.Rendering` | 类库 · `net10.0` · **Silk.NET/OpenGL 后端实现** | `SilkEngine`；`SilkEngine.SourceGen`（Analyzer） | `Silk.NET` 2.23.0、`Silk.NET.Core` 2.23.0、`Silk.NET.OpenGL` 2.23.0 |
| `SandBox` | `src/SandBox` | 可执行（`Exe`）· `net10.0` · **业务示例/组合根** | `SilkEngine.Rendering`、`SilkEngine`、`SilkEngine.Editor` | 无 |

重要事实：

- **不存在 `SilkEngine.Asset` 项目**；资产模型、运行时和契约都在 `SilkEngine` 程序集内，`SilkEngine.Editor` 负责导入和 sidecar。
- `SilkEngine.Rendering` 项目只包含 OpenGL/内置实现；渲染接口、命令结构和渲染资源描述位于 `SilkEngine` 程序集的 `SilkEngine.Rendering` 命名空间。
- `SilkEngine.slnx` 当前收录 5 个项目：`SandBox`、`SilkEngine.SourceGen`、`SilkEngine.Editor`、`SilkEngine.Rendering`、`SilkEngine`。
- `InternalsVisibleTo`：`SilkEngine` → `SilkEngine.Asset.Tests`（遗留项目名，当前无测试项目）、`SilkEngine.Editor`。业务程序集不开放内部实现。

### 2.2 依赖图

```text
SilkEngine.SourceGen  (netstandard2.0, Roslyn Analyzer；无项目依赖)
        ^                         ^
        | Analyzer 引用           | Analyzer 引用
        |                         |
SilkEngine (net10.0, 框架层) <---- SilkEngine.Rendering (net10.0, OpenGL 后端)
        ^
        | ProjectReference
SilkEngine.Editor (net10.0, 资产导入/编辑器侧)

SandBox (Exe) ──► SilkEngine.Rendering
              ──► SilkEngine
              ──► SilkEngine.Editor
```

要点：

- `SilkEngine` 不引用 `SilkEngine.Editor`、`SilkEngine.Rendering`；方向是后者引用框架层。
- `SilkEngine.SourceGen` 只以 **Analyzer** 方式被引用（`ReferenceOutputAssembly=false`），不是运行时引用；它同时挂在 `SilkEngine` 和 `SilkEngine.Rendering` 上。
- `SandBox` 是唯一同时依赖框架层、渲染实现和编辑器导入层的可执行项目。

---

## 3. 命名空间与源码布局

### 3.1 命名空间原则

- **根命名空间 `SilkEngine`** 是 Unity 风格的公开 API 表面，不是只能放组合根。
- 公开场景/组件类型、资产运行时类型、数学值类型、时间、日志门面等留在根命名空间。
- 实现细节放入功能命名空间：资产在 `SilkEngine.Asset.*`，场景内部在 `SilkEngine.Scenes`，渲染在 `SilkEngine.Rendering`，通用机制在 `SilkEngine.Infrastructure.*`。
- 旧的 `SilkEngine.Core.*`、`SilkEngine.Scripting`、`SilkEngine.Internal`、`SilkEngine.Rendering.Abstraction` 已移除，不要再引用。
- 公开类型可能放在功能目录下但 namespace 仍是 `SilkEngine`；不要只凭目录名推断 namespace，以源文件声明和编译结果为准。

### 3.2 当前 namespace / 目录对应

| 路径 | 主要 namespace | 职责与入口 |
| --- | --- | --- |
| `src/SilkEngine/`（根文件） | `SilkEngine` | 公开 API 表面：`EngineHost`、`EngineOptions`、`EngineApp`、`Application`、`Assets`、`Log`、`Time`；场景/组件：`Scene`、`SceneAsset`、`SceneInstance`、`GameObject`、`Component`、`Transform`、`Camera`、`MeshRenderer`、`ObjectId`；资产类型：`Texture`、`Mesh`、`Material`、`Shader`、`Prefab`；数学：`Vector2/3/4`、`Vector2Int`、`Quaternion`、`Color`、`Color32`、`Float4x4`、`Rotator`、`EngineMath` |
| `src/SilkEngine/Asset/` | `SilkEngine.Asset`、`.Abstractions`、`.DataStructure`、`.Payload` | 资产契约、资产 ID/GUID、表/目录、加载源、数据契约（`xxxData`）、CPU 载荷（`xxxPayload`） |
| `src/SilkEngine/Asset/Internal/` | `SilkEngine.Asset.Internal` | 资产运行时：`AssetSystemHost`、`AssetDispatcher`、`AssetRecordStore`、`AssetResolver`、`AssetRenderBridge`、`AssetPump` 等；`Module/` 放 `TextureDataJsonConverter`、`TextureJsonModule`（当前 namespace 仍是 `SilkEngine.Asset.Internal`） |
| `src/SilkEngine/Asset/Internal/Serializer/` | `SilkEngine.Asset.Internal.Serializer` | 资产 artifact 序列化器：Texture/Mesh/Shader/Material/Scene/Prefab |
| `src/SilkEngine/Scenes/` | `SilkEngine`（部分公开类型）、`SilkEngine.Scenes`（内部实现） | 场景/组件子系统：`ComponentTypeAttribute`、`ComponentTypeRegistry` 当前文件位于此目录但 namespace 为 `SilkEngine`；内部实现位于 `Scenes/Internal/ObjectManagement/`、`Scenes/Internal/SceneManagement/`（`ObjectManager`、`SceneRegistry`、`SceneInstantiator`、`SceneGraphValidator`、`SceneRenderCollector` 等），另有 `ComponentFactory`、`ComponentConstruction`、`AssetPinBinder`、`PrefabInstantiator` |
| `src/SilkEngine/Rendering/` | `SilkEngine.Rendering`、`.Assets`、`.RenderCommands`、`.Attributes`、`.Internal` | 渲染契约与基础类型：`IRenderDevice`、`IRenderBackend`、`IRenderPipeline`、`ICommandBuffer`、`IConstantBufferBindingDevice`、`FrameContext`、`RenderItem`、`SceneFrameSnapshot`、渲染命令结构；`.Assets` 为渲染侧资源绑定/上传 |
| `src/SilkEngine.Rendering/`（项目） | `SilkEngine.Rendering.BuiltIn`、`SilkEngine.Rendering.Constants` | OpenGL 实现：`BuiltInPipeline`（纯场景）、`LegacyDemoPipeline`（legacy 2D 演示）、`OpenGLDevice`、`SilkOpenGLBackend`、`UnlitMeshProgram`、渲染常量等 |
| `src/SilkEngine/Infrastructure/` | `SilkEngine.Infrastructure.IO`、`.Serialization`、`.Logging` | 不依赖领域类型的通用机制：`AtomicFile`、`ContentHash`、`PathUtil`；`EngineJson`、`JsonCodec`、`JsonConverterRegistry`；`LogPaths`、`LogSinkAppender` |
| `src/SilkEngine/Logging/` | `SilkEngine.Logging` | 公开日志注入契约：`ILogSink`、`LogRecord`（`Log` 门面仍在根命名空间） |
| `src/SilkEngine/Serialization/Reflection/` | `SilkEngine.Serialization.Reflection` | `ReflectionSerializer`、`SerializationContext`、`SerializeFieldAttribute` |
| `src/SilkEngine/Runtime/` | `SilkEngine.Runtime`、`.Host` | `EngineThread`、`ManagerBase`、`UpdateScheduler`、`ThreadFactory`、`ThreadRegistry`、`MainThreadSynchronizationContext`；`Host/` 为 `MainLoop`、`RenderThread` |
| `src/SilkEngine/Mathematics/` | `SilkEngine.Mathematics`、`.Internal` | `MathValueAttribute` 与内部数学工具；公开数学值类型已在根命名空间 |
| `src/SilkEngine.Editor/Asset/` | `SilkEngine.Editor.Asset`、`.Abstractions`、`.Importing`、`.Sidecars`、`.Table` | `AssetEditor`、`AssetImportRequest/Report/Mode/Failure`、`ProjectLayout`；`IAssetImporter`；导入管线、sidecar、表写入 |
| `src/SilkEngine.Editor/Asset/Importing/` | `SilkEngine.Editor.Asset.Importing` | 共享管线文件：`AssetImportPipeline`、`AssetImporterRegistry`、`AssetScanner`、`ArtifactStore`、`AssetReferenceResolver`、`SidecarPath` 等 |
| `src/SilkEngine.Editor/Asset/Importing/Formats/` | `...Importing.Formats.<Kind>` | `Texture/`（含 `Decoding/Png`）、`Mesh/`、`Shader/`、`Material/`、`Scene/`；**Prefab 暂时与 Scene 同目录、同 namespace** |
| `src/SilkEngine.SourceGen/` | `SilkEngine.SourceGen.Rendering`、`.Mathematics`、`.Diagnostics` | `RenderCommandSourceGen`、`MathValueSourceGen`、诊断分区 |
| `src/SandBox/` | `SandBox` | 业务示例/组合根：`Program.cs`、`ConsoleSetup.cs`、`Demo/`、`Assets/` |

补充：

- 场景资产类型是 `SceneAsset`；运行时场景 API 是 `public static class Scene`，不是 `SceneManager`。
- `AssetSerializerRegistry` 通过 `SilkEngine.Asset.Internal.Serializer` 注册六个 serializer。
- `RenderCommandSourceGen` 的关键元数据名：`SilkEngine.Rendering.Attributes.RenderCommandAttribute`、`SilkEngine.Rendering.ICommandBuffer`、`SilkEngine.Rendering.RenderBackendBase`。
- `src/SilkEngine.Editor/Asset/Importing/Importer` 是当前存在的空目录，未被代码引用；不要向其中放文件，除非有明确设计决定。

---

## 4. 项目约束（[`RULE.md`](RULE.md) 摘要）

> 原文路径：[`RULE.md`](RULE.md)（仓库根目录，受保护文件）。以下为摘要，冲突时以原文为准。

- **授权时效**：所有授权**仅对当次操作有效**，不延续到后续变更。
- **受保护文件**：`RULE.md` 与 `AGENTS.md`（即使尚不存在也算）。修改须获得用户**单次明确授权**，且仅允许**追加新内容**或**修改本次新增部分**，严禁改已有内容。
- **批量更改审批**：涉及 **3 个及以上**代码文件，或与代码紧密相关的文件（配置、资源等）的修改，须事先获得用户明确授权。
- **设计文档**：未经用户要求，`spec` / `design` / `plan` 类文档不得提交到 Git。
- **调试文件**：可参考 `debug`/`Debug` 等目录，但不得把其代码直接复制进正式代码；复用需重写（通用工具方法除外）。
- **架构原则**：组合优于继承，优先接口；优先扩展性与长期维护，提供接口抽象、解耦、配置分离；框架重构应减少调用方负担。
- **反射/`dynamic`**：允许有限使用，仅限初始化或少量低频调用；运行时逻辑禁止高频调用。
- **TDD 边界**：测试代码不得侵入业务/框架层——**不允许**为通过测试给原有代码新增公开 `API`、属性、方法或字段。
- **工作区边界**：未经允许不得查看/更改工作目录外内容；`git` 相关命令须先询问用户。
- **注释规范（D12）**：注释越短越好；public 成员写调用方契约，不写实现机制；`protected override` 用 `/// <inheritdoc/>`；禁止写任务/提案编号，禁止在 public 文档中描述后端实现细节；只改注释时不得改签名与行为。
- **文档/大范围检索**：进行文档编写或代码库大范围检索时，应使用子代理。
- **数据契约命名**：序列化数据契约以 `Data` 结尾，位于 `src/SilkEngine/Asset/DataStructure/`；sidecar 以 `Sidecar` 结尾；CPU 载荷以 `Payload` 结尾。

---

## 5. 常用构建、运行、测试命令

在仓库根目录 `E:\CSharp\SilkEngine` 执行：

| 用途 | 命令 | 说明 |
| --- | --- | --- |
| 构建解决方案 | `dotnet build SilkEngine.slnx` | 构建解决方案收录的 5 个项目；测试项目不在解决方案中 |
| 构建单项目 | `dotnet build src/SilkEngine/SilkEngine.csproj` | 其他项目同理替换路径 |
| 运行示例 | `dotnet run --project src/SandBox/SandBox.csproj -- --frames 180` | `--frames N` 跑满 N 帧后退出；省略 `--frames` 时为 0，长期运行；`--frames 0` 或末尾缺值会报错 |
| Release 运行 | `dotnet run --project src/SandBox/SandBox.csproj -c Release -- --frames 180` | 输出到 `src/SandBox/Build/Release/net10.0/` |
| 查看 SDK | `dotnet --version` | 仓库未固定版本；本机实测为 10.0.405 |
| 测试 | 暂无 | 当前没有测试项目；不要假设 `tests/SilkEngine.Asset.Tests` 存在 |

SandBox 模式参数（互斥）：`--scene`、`--scene-checks`、`--legacy-2d`、`--combined`、`--combined-switch`、`--combined-unload`；默认 `Scene`。

补充事实：

- 运行时会先 `ConsoleSetup` 准备控制台（设置标题、UTF-8，Windows 下关闭 QuickEdit），再由 `Program` 执行编辑器资产导入并调用 `EngineHost.Start(...)` 启动主循环。
- 日志写入输出目录下的 `Log/Log<yyyy-MM-dd>.log`；引擎日志只写文件，控制台保留横幅与里程碑行。
- `SandBox` 的 `Assets/**` 通过 csproj 的 `None Update ... CopyToOutputDirectory="PreserveNewest"` 复制到输出目录。

---

## 6. 协作提示

- 修改前先读相关源码与 csproj，不要凭猜测改依赖关系；依赖关系变更须与 `SilkEngine.slnx`、`ProjectReference` 保持一致。
- 新增带 `[RenderCommand]` 的命令结构体、或使用 `MathValue` 标记时，生成代码由 `SilkEngine.SourceGen` 产出，不要手写或复制生成结果。
- 新增资产类型时同步检查：`AssetTypeIds`、`Asset/DataStructure/`、`Asset/Internal/Serializer/`、Editor 的 `IAssetImporter`/格式导入器、sidecar、资产表写入和 `AssetSerializerRegistry`。
- 导入器按资产类型放在 `Editor/Asset/Importing/Formats/`；当前 Prefab 与 Scene 同目录同 namespace；如果后续拆出 Prefab，需要把 `SceneImporter.ValidateGraph` 和图校验共享逻辑一并抽出。
- `Scene` 是运行时门面，`SceneAsset` 是场景资产类型；不要再使用 `SceneManager` 或把资产类称为 `Scene`。
- 旧公开 API 迁移注意：`IRenderDeviceV2` → `IConstantBufferBindingDevice`；`FrameContext.DeviceV2` → `ConstantBufferDevice`；`RenderPipelineBase.RuntimeCache` → `BindingTable`；`IRenderBackend.Device` 为可空 `IRenderDevice?`；`SceneManager.LoadAdditive/UnloadAdditive` 与 `GameObject.AddComponent(origin)` 已删除。
- `tests/` 与 `docs/` 被 `.gitignore` 忽略，新增测试或文档不会被版本库跟踪（如需提交须先与用户确认）。
- 涉及 3 个及以上文件的改动、或触及受保护文件前，先取得用户单次明确授权。

---

## 7. 当前已知缺口

- **测试缺失**：`tests/` 下没有源码或测试项目，`SilkEngine.slnx` 的测试项被注释；`SilkEngine.csproj` 仍保留指向不存在的 `SilkEngine.Asset.Tests` 的 `InternalsVisibleTo`。`SandBox --scene-checks` 的自检结果只写日志，不能替代可回归测试。
- **TODO 旧章节过时**：`TODO.md` 已追加 2026-12-15 完成记录，但前面的旧 P0/桥接/内容条目仍包含与当前代码不符的描述；排查待办时优先核对源码。
- **构建基线**：最近一次 `dotnet build SilkEngine.slnx --no-incremental` 为 0 错误、3 个既有警告（`RenderPipelineBase` 的 2 个 CS8618、`TextureJsonModule` 的 CA2255）。
- **目录处于整理中**：场景/组件、Editor 导入器目录近期经历重组，文件名和 namespace 的对应可能仍在变化；以当前编译和 namespace 声明为准。
