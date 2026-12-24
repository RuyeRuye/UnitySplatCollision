# Unity Splat Collision

面向 Unity **6000.3** 的独立 UPM 包：SVO 碰撞查询、Viewer 风格步行/飞行、目标导航与单 SVO 位置搜索。不要求高斯渲染器、PhysX、NavMesh、Burst 或额外 Web worker。另装可选 **Unity Physics 扩展**后，可把原生碰撞环境接入同一查询服务。

[English](README.md) · [更新与升级说明](CHANGELOG.md) · [第三方声明](ThirdParty/NOTICE.md)

**首次使用：** [安装](#安装) → [最小接入](#最小接入) → [运行时 API](#运行时-api)。

**专题：** [Body 与原生物理](#body-与可选原生物理) · [坐标与导出](#坐标与数据导出) · [Placement](#附近位置分层查询) · [加载](#加载与内存所有权) · [开发验证](#架构与开发验证)。

## 能力与边界

算法基线为 SuperSplat Viewer **1.43.3**，提交 `453059cefd395e51444188a9909df0b617e3b819`，保留其 MIT 许可与版权。

| 领域 | 提供 | 不提供 |
| --- | --- | --- |
| SVO 查询 | AABB/DDA/octree 射线、实心起点/出口、球/直立胶囊推出、占据采样法线 | 三角网格法线、未导出几何的碰撞 |
| Walk / Fly | Viewer motor、跳跃、共享点击导航、暂停、传送与出生重置 | 标准 KCC 坡度/台阶规则、寻路、自动跳跃、精确 CCD |
| 组合环境 | 注册多个 SVO/原生来源、作用域查询、明确完成状态与残留证据 | 通用多源实心并集出口、自动组合 Placement |
| SplatBody | 有限线性环境运动、重力与接触约束滑动 | Rigidbody 替代品、Body–Body 动力学 |

**Ready 不等于 Engaged。** Ready 仅表示来源数据可用。Viewer Walk 的 **Held** 回退使用合成地板，并可能暂缓真实墙体接入；**Engaged** 才表示真实碰撞已接入。步行积分后解穿，Fly 使用九射线近似 sweep，均不能保证高速运动不穿过薄几何。

**`Physics.Raycast` 不会命中 SVO。** 请用本包 API。基础包不加载 GLB、不配置代理 MeshCollider、不产生 Rigidbody 碰撞回调；安装原生后端也不会让原生 Rigidbody 自动与 SVO 碰撞。

## 安装

- **Git：** 在 **Window > Package Manager > + > Install package from git URL** 中输入：

  ```text
  https://github.com/RuyeRuye/UnitySplatCollision.git
  ```

  包位于仓库根目录，无需 `?path=`；附加 `#<tag或commit>` 可固定已发布版本。
- **嵌入/本地包：** 放入 `Packages/SplatCollision/`，使 `package.json` 直接位于该目录并保留 `.meta`。工程外 checkout 可通过 **Install package from disk** 选择其 `package.json`。

包 ID 为 `io.github.ruyeruye.splat-collision`，无需在 UPM registry 中按 ID 搜索。业务程序集引用 **SplatCollision.Core** 和/或 **SplatCollision.Unity**，运行时代码不要引用 Editor 程序集。0.3 有组件绑定破坏性变更，见[升级说明](CHANGELOG.md#upgrade-notes)。

`SvoPlayerInput` 支持 **Input Manager (Old)**、**Input System Package (New)** 和 **Both**。New/Both 需要可选 Input System 包；Both 只读新后端。两者都未启用时没有设备输入，但仍可注入命令。Unity 6000.3 会跳过缺失的名称程序集引用，因此可选 `Unity.InputSystem` 引用不是强制依赖。

无需外部数据的首次体验，可从 Package Manager 导入 [Basic Roaming](Samples~/BasicRoaming/README.md)。

## 0.4 数据来源与迁移

在 SvoCollider 的 **Source** 选择 **Asset**（已有场景默认值）、**URL**（HTTP/HTTPS）、**Streaming Assets**（相对路径）或 **Local Path**（本机绝对路径，Web Player 不支持）。下面的最小接入示例使用 Asset。外部来源可以跳过资产导入，在 **Voxel JSON Path** 或 **Voxel JSON URL** 填写 `.voxel.json`，同目录的 `.voxel.bin` 自动配对。目录名按普通文件名填写。URL 使用已转义地址，查询串和片段保留。短期签名地址通过代码传入，避免保存在场景里。

编辑模式下外部来源只在点 **Load** 后读取。运行时勾选 **Load On Enable** 可自动加载。切出 Asset 会同时清空引用，可通过一次撤销恢复。不会删除资产。折叠的 **Status** 显示当前状态，展开可核对实际来源、待加载来源、数据量和耗时。耗时从组件调用开始，含异步等待，不含之前 Unity 的资产反序列化。数据量只计 packed 字节。

```csharp
source.ConfigureSource(SvoSourceKind.StreamingAssets, "Room/scene.voxel.json");
await source.LoadAsync(cancellationToken);
```

- 旧 `LoadAsset(asset)` 改成 `Load(asset)`，旧 `SetData(data)` 改成 `Load(data)`。两者失败均返回 false，检查 `LastLoadError`。显式加载保持现有绑定。需要重新绑定时调用 `ConfigureSource(asset)`，然后 `await source.LoadAsync()`。更改绑定会卸载旧数据。保留旧数据直至替换成功时，请直接调用 Load 或 LoadAsync 的显式重载。
- SvoCollider 的命名参数从 jsonLocation、binaryLocation 改为 voxelJsonLocation、voxelBinaryLocation。非标准配对使用 `await source.LoadAsync(json, bin)`。异步失败与取消由调用方捕获。底层 SvoCollisionLoader 参数不变。
- `CancelLoad()` 恢复上次成功的数据。`Unload()` 释放当前实例及 Provider 缓存，保留配置。仍被资产或其他使用者引用的数据不会立即释放。启用中的来源在加载或卸载后不可查询时仍参与过滤，通过 LayerMask 或 IgnoreOwner 排除，或禁用组件退出查询。相关不可用来源继续返回 Unavailable。
- `Failed` 可与 `IsReady` 同时出现，表示替换失败而旧数据仍可查询。分别检查 LastLoadError 和 MappingError。

## 最小接入

1. 导出匹配的 `.voxel.json` / `.voxel.bin`；BIN 没有自描述头。朝向、单位与参数建议见[数据导出](#导出碰撞数据)。
2. 在 Project 选中 JSON，执行 **Assets > Splat Collision > Create Source From Voxel JSON**；生成的 `.svocollision` 清单导入为自包含 `SvoCollisionAsset`。
3. 环境物体添加 **SvoCollider**，指定资产和公共场景 **Root**。启用后自动注册，不需要 Manager 场景物体；默认映射把 Viewer Y-up/右手坐标翻转 Z。
4. 行走添加 **SvoCharacterController / SvoCapsuleShape**，飞行添加 **SvoFlyController / SvoSphereShape**。控制器挂在角色根节点时可留空 **Driven Transform**；分开挂载时绑定实际要移动的角色根节点，不要选其子相机。目标原点按 motor 的眼睛位置解释，不是脚底。可选 **SvoMotionFrame** 独立于环境配置。
5. 需要屏幕拾取或输入时，在 **SvoClickNavigation**、**SvoPlayerInput** 中配置实际 Camera，或在屏幕拾取调用中传入。保持只有一个组件写入角色姿态。使用 **SvoRoamingController** 切换 Walk/Fly 时，两种模式驱动同一对象并共用一个导航器。

选中 SvoCollider 或其 Root 可看 SceneView 占据预览；**Show When Unselected** 保持显示。形状线框在初始化前即可预览，不发查询。胶囊尺寸为世界长度，不随 Transform scale 改变；总高包括两端半球。Inspector 只提示非法尺寸，不修改输入：半径须正且有限，总高须有限且至少为直径（等号合法）。

## 运行时 API

下文是方法体片段，假定已配置组件，由业务提供姿态、射线及取消令牌；引用 `SplatCollision` 与 `UnityEngine` 命名空间。先区分查询域：

| 需求 | 入口 |
| --- | --- |
| 一个 SVO 来源 | `SvoCollider` 或非 Mono 的 `SvoCollisionInstance` |
| 所有已注册环境 | `SplatCollisionManager.Default.Context` |
| 在一个选定 SVO 中搜索目的地 | `source.FindPlacementAsync(...)`，复用 `SvoPlacementContext` |

### 来源查询与控制器命令

```csharp
await source.LoadAsync(jsonUri, cancellationToken: cancellationToken); // 推导 BIN
if (source.Raycast(new Ray(origin, direction), out var hit, 100f, exitSolid: true))
{
    Vector3 normal = source.EstimateSurfaceNormal(hit.Point, direction);
}
walk.SetMoveInput(new Vector2(right, forward));
walk.AddLookDelta(new Vector2(lookRightDegrees, lookUpDegrees));
walk.SetJumpHeld(jumpHeld);
navigation.TryNavigate(new Ray(origin, direction));
walk.TryTeleport(new Pose(eyePosition, rotation));
walk.SetPaused(uiOpen);
```

单源 `ResolveCapsule(center, totalHeight, radius, out push)` 使用**总高**；Core `QueryCapsule` 使用**内部线段半高**。Unity 射线归一化方向，maxDistance 始终为世界距离。`OverlapsSphere/OverlapsCapsule` 检查严格几何穿透（相切为 clear）；`Check*` 使用迭代 resolver 的有效推出阈值。

手动调度先关闭 `UpdateAutomatically`，注入输入后调用 `Tick(dt)`。区分 Motor.Position（权威眼睛位置）、DisplayPosition、Velocity、Grounded 和 Engagement。Core `SvoWalkInput.FromAxes` 把轴值变为帧位移；直接写 MoveRight/MoveForward 时它们是 delta，不是 m/s。视角增量只消费一次，禁用/失焦时应清持续输入。

### 组合环境查询

上面的 SvoCollider / SvoCollisionInstance API 有意只查询一个 SVO。查询已注册的组合环境时，使用 `SplatCollisionManager.Default.Context.BeginQuery()`；启用的 SvoCollider 与可选原生后端自动注册，不需要 Manager 场景物体或手动初始化。不要跨 Play 会话缓存默认服务。

- CollisionRayRequest / CollisionShape 使用世界空间 double 坐标与距离。Scope 是同步操作视图：不能跨 await/yield、帧，不能在操作中变更注册或修改/模拟原生世界。失效/已释放/被复用的 scope，以及其他 context 的命中令牌返回 Stale。延迟法线必须在原有效 scope 内请求。
- Complete 且 found=false 才是完整未命中。Unavailable、Unsupported、Stale、InvalidInput、BudgetExceeded、BufferTooSmall 都不是“没碰到”或“已经净空”。
- 严格重叠、位置修正和速度接触约束是不同能力。Resolve 只有最终残留/容差证据完整时才能报告 Converged；没有 push 不证明净空。微小严格穿透可以在容差内，Unknown 不证明收敛。累计位置修正不是速度接触法线。
- 运动查询目前只支持球/胶囊；胶囊必须与每个相关 SVO 来源的 Up 对齐。不支持多源实心并集 ExitSolid，内部命中也不能伪造表面法线。

### Unity 类型与查询便利入口

引用 SplatCollision 命名空间即可使用 Vector3.ToSvoVector3()、SvoVector3.ToVector3()、Ray.ToCollisionRayRequest()、CollisionRayRequest.ToRay() 和 Bounds.ToCollisionBounds()。这些只复制分量，不改变坐标系、轴向或单位；ToVector3 会缩减 double 精度。世界/局部变换继续显式使用 mapping/frame。

```csharp
var context = SplatCollisionManager.Default.Context;
var status = context.Raycast(camera.ScreenPointToRay(screenPoint), out var hit, out bool found,
    maxDistance: 100); // 一次性查询内部 using；默认求出法线。
if (status == CollisionQueryStatus.Complete && found)
{
    Vector3 point = hit.Point.ToVector3();
    Vector3 normal = hit.HasNormal ? hit.Normal.ToVector3() : Vector3.zero;
}

using var scope = context.BeginQuery(); // 多次相关查询需要显式作用域。
status = scope.Raycast(new Ray(origin, direction), out hit, out found, maxDistance: 100, needNormal: true);
var overlapStatus = scope.QuerySphere(origin, .2, out bool overlap);
var resolved = scope.ResolveCapsule(origin, Vector3.up, .2, .7);
```

只在 Complete 时解释命中/重叠输出；Resolve 还需检查 Converged 与残留。便利层保留原 CollisionHit / Status，不包装为 Unity RaycastHit。一次性查询已释放 scope，不能拿其 hit 在新 scope 中延迟求法线。

BeginQuery 必须 using 或主动 Dispose。遗漏会失去 lease 池复用，持有 scope 还会保留快照引用；不是每次遗漏都造成永久 native 泄漏，但不能依赖 GC 管理操作边界。scope 的副本共享同一租约，释放一个则全部失效；IsValid 不能检测所有非法跨帧使用。默认 BeginQuery() 与便利层省略 filter 使用 CollisionFilter.All；default(CollisionFilter) / new CollisionFilter() 是零 mask，不是 All。

### 运动控制器与形状

`Configure(SvoMotionFrame frame = null, Transform drivenTransform = null)` 绑定运动坐标和要移动的对象，不选择环境几何。`DrivenTransform` 返回有效目标：已指定的 Transform，留空则为组件宿主。控制器不会搜索 Camera。Play 中已绑定的目标被销毁后，运动失败而不是改为移动宿主；显式指定新目标或清空绑定即可恢复。

无 Frame 时使用带 Viewer Z 反射的世界坐标。仅 Reset 推断父级 Frame，显式清空后不会补回。真正重绑时从所选目标的现有姿态开始，旧输入、出生点和导航失效。相同参考锚点的运动仍携带角色；Play 中丢失已绑定的 Frame 不回退到世界坐标。

Walk 使用胶囊以支持眼睛偏移、探地和 Held/Engaged；Fly 使用球体近似 sweep。形状不注册环境、不自动组成 compound。`SvoMotionShape` / `CollisionShape` 只表达球/胶囊，新增 Box 子类本身不会获得 Box 碰撞；自定义移动可复用已有查询，其他几何还需扩展数值契约、相关后端及运动算法。

胶囊须与每个相关 SVO 的 Up 对齐。斜地面不等于倾斜运动 Up；Frame 与 SVO 一起旋转可保持兼容，仅倾斜 Frame 而不倾斜 SVO 返回 Unsupported。Fly 球体无此轴向限制。预览使用真实数值姿态：Walk 为映射 Up 与眼睛到中心偏移，Body 为显示中的身体中心。

### 自体排除与命中身份

Walk/Fly 运动与点击拾取都声明 **`DrivenTransform.gameObject`** 为查询 owner。导航器宿主、Motion Frame 与环境 Root 不决定 owner。分开挂载的 Controller 宿主不会自动排除。SplatBody 始终驱动自己的 Transform，因此声明自身 GameObject。

后端解释该身份：Unity Physics 扩展排除 owner 和子物体上的 Collider，父级 Collider 仍参与查询。需要排除的自有 Collider 应放在被驱动对象或其子层级。SVO 使用来源组件引用身份，不按 GameObject 子树匹配；其 `hit.Feature` 仍是实际 `SvoCollider`。

```csharp
using var scope = SplatCollisionManager.Default.Context.BeginQuery();
var status = scope.Raycast(request, out var hit, out bool found);
if (status == CollisionQueryStatus.Complete && found &&
    hit.Feature is SvoCollider source && source.TryGetInstance(out var instance))
{
    Vector3 sourceUp = instance.Mapping.WorldUp;
}
```

`request` 是有效世界空间 `CollisionRayRequest`。原生命中携带实际 Unity `Collider`，自定义后端可有其他 Feature 身份。当前来源实例不是保留的命中快照，延迟法线只可在原有效 scope 中求。运动/传送 Up 使用 `controller.TryCaptureMotionFrame(out var mapping, out var error)` 的 `mapping.WorldUp`，不要让最近环境源决定它。目前没有最近来源发现 API；Placement 可保留业务明确选择的 SVO，或通过真实命中取得来源。

默认服务/Context 限主线程访问，不跨 Play 会话缓存服务，也不能用缓存 Context 绕过限制。无引擎依赖不代表可并发访问。

### 输入注入与 UI

SvoPlayerInput 的 Controller 字段可绑定实现 ISvoRoamingController 的 MonoBehaviour；指定 Roaming 时以其 ActiveController 为唯一目标，不向所有 enabled controller 广播。设备读取/鼠标交互与移动解释分离：默认 Walk/Fly handler 分别解释平面移动/跳跃、空间移动及各自快慢倍率。自定义 controller 通过当前适配器的 RegisterHandler<T>(factory) 注册 ISvoPlayerInputHandler；注册匹配精确运行时类型，不做反射扫描/隐式基类选择。工厂在绑定时执行一次，handler 只注入命令、不读取设备或推进 motor。切换、暂停、失焦和禁用清理旧 handler；没有 handler 时 LastError 明确说明，不默默只转镜头。

```csharp
// 自定义类型由业务提供；注册只影响当前 input，不修改全局状态。
input.RegisterHandler<MyController>(target => new MyPlayerInputHandler(target));
input.Configure(myController, navigation, viewCamera);
```

输入方向是“设备/业务/AI 适配器 → Controller → Motor”，控制器不主动查找输入组件。使用 SetMoveInput（Walk 为 Vector2，Fly 为 Vector3）、AddLookDelta、Walk 的 SetJumpHeld 和 SetInputSpeedMultiplier；视角增量消费一次，禁用/失焦时应清理持续输入。默认顺序是适配器先注入、控制器后更新；手动调度也先注入再 Tick。没有明确仲裁策略时，不要让两个手动输入适配器同时驱动同一控制器。

- **新 Input System**：安装该可选包并启用 ENABLE_INPUT_SYSTEM 时，SvoPlayerInput 读取 Keyboard/Mouse。Both 模式只选择新后端，不叠加两套 API；即使设备暂时缺失，也不切到第二套输入。
- **旧 Input Manager**：仅启用 ENABLE_LEGACY_INPUT_MANAGER 时，同一个 SvoPlayerInput 使用 UnityEngine.Input，不需要安装新输入包。按键直接读取；视角使用标准 Mouse X / Mouse Y 轴（默认 sensitivity=.1），自定义轴灵敏度会影响转向速度。新旧后端共用 Browse/FirstPerson、点击/拖动、焦点、锁鼠标和 UI 暂停逻辑。
- **目标导航**：SvoPlayerInput 通过 ISvoNavigation 分派，SvoRoamingController.ActiveNavigation 提供当前导航器。SvoClickNavigation 负责拾取、锚点、标记和取消；绑定的 ISvoNavigationController 提供对应模式的 ISvoNavigationSteering。当前是直线目标推进，不提供路径规划。
- **Web**：与桌面共用 Unity 输入 API，没有自定义 native/JavaScript 输入桥接。输入层唯一的 Web 专用设置是 Unity WebGLInput.stickyCursorLock，用于光标锁定行为；浏览器焦点、指针锁定限制和 Escape 仍需 Web Player 验收。

Browse 默认自由鼠标、左拖视角、短点击导航，WASD/方向键移动、Space 跳跃、Q/E 飞行下降/上升、Shift/Ctrl 调速。触摸屏在 Browse 下支持单指拖动视角和轻点导航；FirstPerson 仍是桌面锁鼠标模式，Esc 回 Browse。宿主可绑定 `IsPointerBlockedAt(screenPosition)` 阻止触摸和鼠标点击穿透 UI（已有的 `IsPointerBlocked` 仍支持鼠标）。通过 `SetUiMode` / `ResumeNavigation` 暂停或恢复场景输入。包不引用 uGUI；Web 模板不要在 Browse 入口另行强制锁鼠标。

外部控件通过 `SetMovementSource(ISvoPlayerInputSource)` 接入，传入 `null` 解除绑定。`TryReadMovement` 返回 `true` 时，以 `SvoPlayerInputState` 替代当帧键盘的移动、跳跃、调速或飞行升降状态；返回 `false` 时继续使用键盘。视角和点击仍由输入组件处理。输入源的 `ResetInput` 应丢弃按住状态及未消费的按键，避免焦点丢失、UI 暂停或控制器切换后继续执行旧输入。

### 导航、模式与出生点

`SvoRoamingController.Mode` 返回已成功应用的模式。API `TrySetMode` 和 Play 中 Inspector 修改共用切换流程；序列化请求在输入 Update 前应用。切换只交接同一角色。两种模式可以挂在不同的对象上，但必须驱动同一 Transform。成功后取消旧目标、清除旧运动和输入、保留暂停状态。目标不一致或准备失败时，原模式、姿态和导航保持不变。重复相同模式不重置速度。视角仍是沿映射 Up 的 yaw/pitch，不是自由滚转相机。

`ActiveController`（`ISvoRoamingController`）和 `ActiveNavigation`（`ISvoNavigation`）提供统一生命周期；Walk/Fly 各自 motor、输入轴与积分方式仍独立。协调器可补全本地控制器和导航器的空引用。相机在输入或导航适配器中配置，不属于运动控制器。运动 Shape 不自动组成 compound。

点击移动速度为“目标业务倍率 × 控制器 SpeedMultiplier × 当前输入倍率”，每帧只组合一次。导航途中按/放 Shift/Ctrl 即可改变速度，不固定为点击当帧的键值，不重建目标或重置转向/制动；飞行不会通过事后放大位移来破坏刹车和 FOV 停靠。

```csharp
roaming.TrySetMode(SvoRoamingMode.Fly);
roaming.ActiveNavigation?.TryNavigateTo(worldPoint, worldNormal);
roaming.CaptureSpawn(); // 初始化后显式替换共同出生点，可不调用
bool restored = roaming.TryResetToSpawn(); // 精确恢复，不自动另找位置
// roaming.TryResetToSpawn(adjustPosition: true); // 显式选择重新出生调整
```

共同初始出生点保存绑定 Motion Frame 的 canonical 位置/yaw/pitch，无 Frame 时为世界参考系；POI、模式切换及 data revision 不覆盖。相同 Root 平移/旋转/统一缩放后随之映射；更换有效的被驱动对象或 Motion Frame 后，旧出生点失效，新绑定捕获自己的出生点。reset 重新判断 Held/Engaged，不恢复旧速度、跳跃 latch、last-clear 或合成地板，保留 UI 暂停。独立 Walk/Fly 也有相同出生 API。`TryInitialize()` 可在暂停期间只初始化、不推进时间。

```csharp
navigation.Configure(walk, viewCamera);
roaming.Configure(walk, fly, navigation);
roaming.ActiveNavigation?.TryNavigateTo(worldPoint, worldNormal);
```

SvoClickNavigation 管理拾取、锚点、标记与取消；绑定的 ISvoNavigationController 提供 ISvoNavigationSteering。自定义 MonoBehaviour 可实现这些契约，不必继承 Walk/Fly。拾取目标跟踪命中来源/版本；TryNavigateTo(point, normal) 使用世界坐标，四参数重载可指定 Transform 锚点。拒绝的新拾取不替换已有业务目标。原生实心起点若需 ExitSolid 仍不支持，自体排除不意味着可跳过任意包含起点的实体。

MarkerStyle 控制显示、颜色/alpha、世界半径/线宽与法线偏移。运行时修改下一次活动绘制生效，非法值隐藏；分段数和内部预算不是公开调参项。

## Body 与可选原生物理

### SplatBody

SplatBodyMotor / SplatBody 提供线性重力、速度、环境阻挡/滑动、运动学 MovePosition、传送与可选插值；显式选择一个球/胶囊 Shape，不强制或自动添加 Sphere。仅在创建/Reset 时自动填入唯一的本地 Shape；多个时要求明确绑定，没有时 Tick 返回 InvalidInput。必须有逐接触速度约束，只有位置修正能力的提供方不能启用 Body 积分。不提供 Body 配对、质量/角动力学、堆叠保证、关节、摩擦/反弹模型或 Rigidbody 回调。

MovePosition 仅用于运动学模式，在下个固定步消费且不施加重力；传送重置速度/插值。失败保留已提交位置并使瞬态状态失效。传送失败（含非法坐标、环境不可用）也会清 queued MovePosition、速度和插值跟踪，不移动 Transform、不发清理查询；通过 LastQueryStatus 判断原因。FixedUpdate 自动推进，不要同时手动 Tick。积分有界且离散，不是精确 CCD；内部限制不是公开调参项。数值限制见[查询实现边界](ThirdParty/PORTING.md#query-completeness-and-implementation-limits)。

```csharp
var shape = actor.AddComponent<SvoSphereShape>();
var body = actor.AddComponent<SplatBody>();
body.Configure(shape);
body.IsKinematic = true;
body.MovePosition(nextWorldPosition); // 下次自动 FixedUpdate 消费。
```

### 可选 Unity Physics 扩展

另装 `io.github.ruyeruye.splat-collision.unity-physics`（需要 Unity Physics 模块）。两个包独立发布，扩展 0.3.0 声明依赖基础包 0.3.0，也兼容基础包 0.4.0。每个参与查询的 PhysicsScene 启用一个 `SplatUnityPhysicsBackend`。普通 additive 场景共享默认 PhysicsScene，合计只需一个。基础包不引用扩展程序集或 PhysicsModule。安装、primitive/convex Collider、过滤、同步、代理和精度限制见扩展自带 README；此处不假定扩展存在独立发布 URL。

## 坐标与数据导出

### 坐标映射

`WorldFromRaw = Root × Calibration × AxisMap × VersionCorrection`。

- 缺 version 或 1.0：原始 X/Y 翻转；1.1 不需要。Core 已修正，调用方不可再重复修正。
- 默认 SuperSplat Y-up → Unity 预设是 **Flip Z**；RawUnity 不做额外手性映射。支持偏移、旋转、统一单位比例与自定义有符号轴。
- Root 的完整祖先矩阵只能平移、旋转、正统一缩放；拒绝非均匀、剪切和意外反射。显式 AxisMap 允许反射，自定义轴必须恰好用遍 XYZ。
- Unity 查询的距离、半径和总高是世界单位；胶囊沿映射后的数据 Up，不强制世界 Y。
- 环境 Root 只移动几何，显式 Motion Frame 的 Root 才携带角色与出生坐标。业务目标默认世界坐标，可用四参数 TryNavigateTo 显式锚定；拾取目标只跟踪命中来源。已绑定的环境 Root 被销毁或直接清空时，来源查询失败，不会静默切到世界坐标。需要主动切换时，调用 `source.ConfigureRoot(null)` 或使用 SvoCollider Inspector 的 **Use world space Root**；这与清空控制器 Motion Frame 不同。
- 非 Mono `SvoCollisionInstance` 接受 world-from-**canonical** 矩阵，不要传入已经重复版本修正的 raw 矩阵。相机旋转由 forward/up 重建，反射矩阵不能直接转 Quaternion。

### 导出碰撞数据

导入 Unity 前，先使用 [splat-transform](https://github.com/playcanvas/splat-transform) 将高斯模型导出为 SVO 碰撞数据。参见官方[碰撞生成指南](https://developer.playcanvas.com/user-manual/splat-transform/collision/)和[体素格式说明](https://developer.playcanvas.com/user-manual/splat-transform/voxel-format/)。输出文件名使用 `.voxel.json` 时会同时生成对应的 `.voxel.bin`；本包只需要这两个文件，无需 `--collision-mesh` 生成的 `.collision.glb`。参数以安装版本的 `splat-transform --help` 为准。

#### 朝向、单位与种子

**先对齐模型，再执行填充和挖空。** 模型语义上的“上方”必须朝向处理坐标的 **+Y**：地面填充沿 Y 轴、以 XZ 为水平面，挖空形体也沿 Y 轴直立；工具不会自动识别重力方向。需要时先在建模工具中烘焙旋转，或用 splat-transform 的 `--rotate` 修正输入。只在 Unity 中旋转 Root 不能修复沿错误方向生成的填充结果。渲染模型与碰撞数据须使用一致的导出变换，并在 Unity 中保持对应映射。

以下参数以 **1 数据单位 = 1 m** 为前提；若数据未按米标定，应先统一缩放或换算全部长度。`--seed-pos x,y,z` 使用处理后的模型坐标，放在目标可通行区域的内部空处。挖空以该点附近作为形体中心搜索，不是脚底或相机眼睛坐标：可从地面以上约挖空高度的一半开始，并为体素取整留出净空。室内选房间中央，室外选人可站立位置上方的身体中心；避免墙内、地面下和网格外，并检查导出日志中的种子阻塞/越界警告。

#### 参数建议

下表是调试起点，不是所有扫描都适用的预设。先检查原始占据，再按需要添加处理，重点检查门洞、薄墙、楼层和真实地面缺口。

| 场景 | 建议起点 |
| --- | --- |
| 室内漫游 | 体素先用 0.1–0.15 m。封闭房间可尝试 `--voxel-external-fill 1.6`；开放门窗或不完整扫描要检查是否封闭失败或误封通道。地面有洞时再加 `--voxel-floor-fill 1.0`，必要时逐步增至 1.6。挖空可从 `--voxel-carve 1.7,0.25` 起调，高度约 1.6–1.8 m、半径约 0.25–0.35 m，并与运行时角色尺寸匹配。增大尺寸可能排除窄门和低通道。 |
| 街景 / 室外 | 通常不开外部填充。地面有洞或需要补实地面下方时才启用地面填充，并检查桥下、地下和多层空间是否被误填。只需保留已有墙体碰撞时可先不做填充；需要整理种子连通的可通行区域时再加挖空。挖空不是“防穿墙”开关，也不会补出扫描中不存在的墙面。 |
| 城市 / 大范围 | 体素先用 0.2–0.5 m，或先用 `--filter-box xMin,yMin,zMin,xMax,yMax,zMax` 裁剪到目标街区，再对局部提高精度。粗体素可能丢失薄墙或窄通道，需要按实际碰撞效果取舍。 |

外部填充的数值是封缝膨胀距离，地面填充的数值是 XZ 补洞尺度，**都不是人物高度**。挖空基于种子连通性，不是 NavMesh 烘焙；未连通的区域可能不再保留为可通行空间。

已安装 splat-transform 后，以下示例导出一个 Y-up、米制房间；假设地面约为 Y=0，`(0,0.9,0)` 位于房间内部。路径、种子和参数应替换为实际数据：

```sh
splat-transform room.ply --voxel-size 0.1 --seed-pos 0,0.9,0 --voxel-external-fill 1.6 --voxel-carve 1.7,0.25 scene.voxel.json
```

**大范围不宜直接使用 0.05 m。** 填充/挖空使用的可变网格按 4×4×4 体素块寻址，块数约为 `ceil(Lx/(4s)) × ceil(Ly/(4s)) × ceil(Lz/(4s))`，其中 `s` 为体素大小，`L` 为网格三轴跨度。超过 `2^32` 块时工具会拒绝处理（参见上游[可变网格检查](https://github.com/playcanvas/splat-transform/blob/main/src/lib/writers/write-voxel.ts)）；例如 500×500×200 m 在 0.05 m 下约为 62.5 亿块，已超限。并非所有“几百米”场景必然超限，实际还取决于高度跨度、网格对齐和离群点；低于寻址上限也可能先触及内存安全或输出格式限制。应先裁剪、清除离群点或降低分辨率，而不是只看最终稀疏 BIN 的大小。

## 附近位置分层查询

```csharp
var context = new SvoPlacementContext(); // 可复用；一个 context 同时只进行一个查询
var request = new SvoWorldPlacementRequest(poiWorldPoint, 3, 2, 2,
    SvoPlacementKind.Standable);
var result = await source.FindPlacementAsync(context, request, cancellationToken);
if (result.Search.Status == SvoPlacementStatus.Found)
    character.TryTeleport(new Pose(result.EyePosition, rotation), adjustPosition: false);
```

Core 使用 canonical 单位的 SvoPlacementRequest，通过 Search 或 Begin/Step；Unity instance/组件有 FindPlacement，组件另有可取消、可失效的 FindPlacementAsync。上下范围沿映射后的数据 Up。结果区分 surface、foot、capsule center、eye、normal、distance 和只读诊断。查询不移动角色、不改 POI 地理锚点。

1. Surface：所有暴露体素面中心。
2. Ground：沿 canonical Up 的支撑面，保留同一柱的多个楼层，不只取最高屋顶。
3. Standable：整个圆盘 footprint 的支撑、高差/估计坡度和已知网格内的严格胶囊净空。
4. LocallyReachable：从有限域内合法脚底 anchor 出发，在含楼层身份的四邻接图上搜索；过渡使用保守 swept AABB 和整个扫过支撑矩形，端点或稀疏采样不构成连续通路保证。可能保守拒绝实际可行的窄道/台阶。

“最近”只针对**完成的离散候选域**（体素面中心），不是连续全局最近；并列按 canonical Z/Y/X、面枚举顺序确定。Found、NotFoundInDomain、SearchLimit、InvalidInput/InvalidAnchor、Stale、Cancelled、InProgress 明确分开。预算中断候选不视为已证明最近；访问/队列/形体与体素比例预算内部固定。

SVO 没有建筑/室外标签；室外 anchor 只能筛选连通域，室内若与室外连通仍可能入选。不是 NavMesh，不自动绕障/执行路线，不改 POI CSV。

### 必需与优选目的地空间

```csharp
var request = new SvoWorldPlacementRequest(poi, 5, 2, 2,
    kind: SvoPlacementKind.Standable,
    requiredSpace: SvoWorldPlacementSpace.Cylinder(.4f, 1.8f),
    preferredSpace: SvoWorldPlacementSpace.Box(new Vector3(2, 1.8f, 2)));
var result = await source.FindPlacementAsync(workspace, request, cancellationToken);
if (result.Search.Status == SvoPlacementStatus.Found)
    Debug.Log(result.Search.MeetsPreferredSpace);
```

搜索半径是候选域，角色尺寸是实际身体，required/preferred 是额外的**目的地**空间。完整体积须净空，整个水平投影须有允许高差内的支撑，域外不当已知安全。box 尺寸、脚底相对 Bounds 偏移使用世界长度，但轴向跟随映射后的数据坐标，不固定为世界 XYZ。

required 为硬条件；完整域搜索结束后优先取满足 preferred 的最近点，没有才退到仅满足硬条件的最近点，不用任意距离权重。额外站立空间仅支持 Standable/LocallyReachable。局部连通图仍按真实身体保留窄门过渡节点，不因目的地要开阔就禁止穿门。`SpaceChecks` 是诊断计数，不是可调预算；超限返回 SearchLimit，不能将部分结果称为最近开阔点。空体素不代表采集置信度，不能补齐扫描缺失或判断室内外。

## 加载与内存所有权

从主线程调用 Unity async API。本地原生文件使用文件 IO，HTTP/Web/Android StreamingAssets 使用 UnityWebRequest。Player 不能读取任意 Editor Assets 路径；远程 Web 的 JSON/BIN 都需 CORS。LoadFile(path) / LoadAsync(url) 会推导 .voxel.bin 并保留 URL query/fragment，非标准命名显式指定 binaryLocation。

新请求取代旧请求；卸载、禁用和销毁取消未完成工作。调用方处理异常/取消。Loading 期间组件暂停查询和运动，完整校验后才提交；替换失败保留旧数据并报告 Failed/LastError。校验 metadata、packed 长度、EOF、引用、树结构与版本。

### Packed 数据所有权

- `FromBytes` / `CopyFrom(byte[]/ReadOnlyMemory<byte>/ReadOnlySpan<byte>)` 默认复制一次到最终存储，隔离调用者后续修改。
- `TakeOwnership(byte[])` 校验但不复制；调用者放弃所有修改、池归还权利。
- `Borrow(ReadOnlyMemory<byte>)` 只支持数组背书，保留切片与偏移（包括非对齐切片），不复制。**所有可写别名必须始终不变，全部消费者结束前不能还池。readonly 不等于 immutable。** 不接受无法延长生命周期的 disposable MemoryManager。
- Unity `Load(json, NativeArray<byte>)` / `.ReadOnly` 同步直接复制一次到 Core 最终存储，不先 ToArray。返回后可 Dispose 输入；失败也不释放调用者内存。不提供长期 Native 指针借用。
- `PackedBytes` 是不分配的只读视图；某个 collider.Unload 不会销毁其它用户共享的数据。
- 文件异步直接填最终精确长度数组；Native HTTP/Android 使用复用 64 KiB DownloadHandlerScript 分块。Web 使用 DownloadHandlerBuffer，取其 managed `data` 数组作为最终 Core 存储。引擎完整响应缓冲、浏览器缓冲可能与最终数组共存；进度/Content-Length 超限会中止，但**不能据此保证浏览器/引擎的硬内存峰值上限**。这不是端到端零拷贝。
- 异步 JSON 上限 1 MiB，BIN 上限 256 MiB；检查精确长度、EOF 和结构。bitset validator 分帧校验，不新增 worker。

### 来源清单与 Player 资产

清单保存 JSON 和 BIN **各自的资产 GUID**。只在 importer 的一处绑定面板修改，然后使用 Unity **Apply/Revert**；资产面板只显示数据统计。编辑字段不会立即写清单：

```json
{ "metadataGuid": "<JSON资产GUID>", "binaryGuid": "<BIN资产GUID>",
  "metadataHint": "scene.voxel.json", "binaryHint": "scene.voxel.bin" }
```

GUID 是唯一定位依据，路径仅供阅读，缺失时不按同名文件回退。源移动/改名保持关联；删除后以相同文件名重新创建、但 GUID 不同时必须重绑。不支持基于文件名的旧清单；此类清单需要重新创建或按 GUID 重新绑定。

导入 SO **序列化完整元数据和 packed bytes**，不是 Player 的路径索引。Player 引用该资产即可使用，不需要原始文件或 StreamingAssets；干净 Editor 重导入仍需要源资产，不能把缓存当备份。普通 JSON/BIN 导入器不受影响。

包内源文件通过解析后的物理位置读取。Git/registry 安装包只读；可编辑的 .svocollision 应建在 Assets 下，不写 Library/PackageCache。绑定校验/写入失败保留未应用草稿，Revert 恢复已保存绑定。

packed 资产没有序列化 JSON/BIN Object 引用，GUID 导入依赖本身不会把原文件打包进 Player。Resources/StreamingAssets/Addressables、单独源文件引用或多份自包含资产仍可能重复 payload；这不是全局去重服务。

## 架构与开发验证

- **SplatCollision.Core** 无引擎依赖。Runtime/Logic 下的 Core（上游对应 SVO/Viewer 算法）、Placement（单 SVO 位置搜索）、Composition（提供方注册与查询协调）共用一个程序集。
- **SplatCollision.Unity** 位于平级的 Runtime/Unity，负责来源自动注册、无场景物体的默认服务、运动参考系/形状、控制器、SplatBody 与加载；Input System 适配可选。**SplatCollision.Editor** 隔离导入、Inspector 和 SceneView 预览；可选 **Unity Physics 扩展**独立成包。
- 依赖方向：Core 不依赖 Placement/Composition；Placement 可依赖 Core，不承担 Composition 生命周期；Composition 可依赖 Core，确需组合搜索时可调用 Placement。Unity 适配这些逻辑，底层不反向依赖 Unity。

### 直接使用 Core

Core 以上游模块职责和领域术语为蓝本，采用 C# 类型与 PascalCase 命名。`SvoVoxelCollision` 提供碰撞查询，`SvoWalkMotor` / `SvoFlyMotor` 执行运动积分，`SvoWalkSource` / `SvoFlySource` 生成目标导航输入。Core 使用 canonical 坐标，Unity 包装层提供世界坐标查询和组件调度。模块对应与适配见[移植架构](ThirdParty/PORTING.md)，API 变更见[更新记录](CHANGELOG.md)。

```csharp
var collision = new SvoVoxelCollision(data);
collision.QueryRay(canonicalOrigin, canonicalDirection, maxParameter, out var hit, exitSolid: true);
// QuerySphere / QueryCapsule return a bool and an out SvoVector3 push.
var motor = new SvoWalkMotor();
motor.Attach(collision);
motor.Enter(canonicalEye);
var walkSource = new SvoWalkSource();
walkSource.NavigateTo(canonicalGoal);
SvoWalkInput frame = walkSource.Update(dt, motor.DisplayPosition, motor.Yaw);
motor.Update(dt, frame);
```

### 运动默认值与进入策略

- Walk/Fly 的 AdjustSpawn 默认 true；首次进入和尺寸/单位重配时应用，普通 Tick 不重复出生调整。组合策略使用 Walk 向下探地及有界位置修正，不伪造公共体素分辨率；false 跳过调整，保留进入姿态，但仍真实判断 Held/Engaged；之后正常运动仍可能改变位置。
- Core Walk 的 Enter 提供显式 bool 调整参数重载。TryTeleport(pose) 使用默认调整行为；TryTeleport(pose,false) 仅为本次操作禁用调整，先验证整个 pose 再修改状态。
- 添加 SvoFlyController / SvoRoamingController，并配置一个共享 SvoClickNavigation；协调组件保证同一角色只有一个姿态写入者，切换时取消旧目标、重新绑定导航策略并清输入/残留运动。UI 暂停和 POI 传送应经过当前模式。`TrySetMode(SvoRoamingMode.Fly)` 与 Browse/FirstPerson 鼠标模式正交。
- Fly 使用 .2 m 相机球体、完整 forward/right/up，无重力，按显示帧执行，不套步行固定步进。SvoSphereMover 是 9 射线近似 sweep、.001 m skin、最多 3 次滑动、sphere resolve 和 last-clear 回退，**不是精确球体 CCD**。
- Core 单源的体素壳搜索保留；组合控制器使用独立出生策略。Loading/Unsupported/预算不足不变成 miss，失败保持已提交眼睛姿态、丢弃候选 motor；catch、暂停和禁用不调用可能查询的 ResetMotion。
- SvoFlySource 三维转向、加减速、FOV 停靠 .75–4 m，低于 .25 m/s 持续 .5 s 停止受阻导航，无寻路。WASD/QE 三维飞行有 .992/.993 键盘加减速阻尼，Shift×4 / Ctrl×.25；Walk 保留 ×2/×.5。

Walk 固定 1/60 s、最多 10 子步，累积帧输入并插值显示，五射线探地与弹簧阻尼跟随。默认总高 1.5 m、半径 .2 m、眼高 1.3 m、跳跃初速 4 m/s、重力 9.8 m/s²。跳跃需释放再按。控制器的 Hover Height 默认 0.2 m。适当增大可减轻楼梯和不平整体素上的视角抖动，同时会抬高胶囊和视角。设为 0 可贴地。组合碰撞在行走子步中无法收敛时回退该子步并重新校验位置，视角仍可更新。Walk 目标小于 .5 m 到达，低于 .6 m/s 持续 .2 s 判受阻。算法不提供标准坡度/台阶规则。

### 性能与预览契约

CPU 查询复用局部 packed reader/叶区，均匀区省略占据读取；射线仍逐边界累加，保持浮点分组、Z/Y/X 并列顺序和 raw 出口 voxel。候选顺序与 solver 容差不变，热路径使用局部 reader/值类型，不逐次分配托管 scratch。

映射按实际 Root 身份/矩阵、mapping 身份与全部字段失效，缓存 inverse/raw/bounds，覆盖同帧变更及非法恢复，不靠 frameCount 或 Transform.hasChanged。

Editor GPU words 按 Data 引用共享；source/SceneView/映射各保留输出缓存。使用 64 KiB 复用上传块，不另建完整 uint payload。静止视图复用 dispatch，关闭视图、隐藏/移除来源和重载释放资源。计数器是资源/提交数量，不是 GPU 执行时间。完整叠加仅 Editor 提供，无 compute 时为有界局部线框，不提供 Player overlay。

### 验证与复现

固定 fixture 覆盖 200 条 ray、100 次球/胶囊查询、360 帧混合帧率 Walk 和 40 帧导航，容差 1e-8；不包含 Fly 逐帧序列。从包目录运行现有 fixture：

```sh
dotnet run --project Tools~/CoreChecks/CoreChecks.csproj -- Tests/Fixtures/upstream-1.43.3.json
```

重建 fixture 是独立的上游维护操作：`node Tools~/Reference/generate.mjs <supersplat-viewer路径> Tests/Fixtures/upstream-1.43.3.json`。生成器校验固定提交，运行未修改的 TypeScript，仅在 PlayCanvas 数值类型边界使用 shim；普通检查不重新生成。

开发入口：[CoreChecks](Tools~/CoreChecks/README.md)、[InputChecks](Tools~/InputChecks/README.md)、[PlayerSmoke](Tools~/PlayerSmoke/README.md)。Tools~/CompositionChecks 以 SourceLayer=CoreOnly/Placement/All 检查目录依赖；Tools~/AllocationChecks 是校准后的 .NET scope/ray/resolve 分配检查，不证明 Unity/native 零分配。Tools~/IsolationChecks 使用真实引擎模块检查基础 Unity/样例层，可覆盖无输入、Legacy/New/Both 和 Native/Web 条件，但不是 Player 构建。

Unity Test Framework 存在时启用包内 EditMode/PlayMode 测试程序集，不是运行时强制依赖。数值 fixture、生命周期测试、原生后端测试和 Native/Web smoke 各有覆盖边界；实际通过数、平台版本、性能与未测范围记录在使用本包的工程验证文档中，不作为所有平台的认证。Tools~ 不被 Unity 导入；命令行检查使用 .NET 10，测量取决于平台与工作负载。
