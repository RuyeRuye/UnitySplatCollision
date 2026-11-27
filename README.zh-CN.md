# Unity Splat Collision

独立 UPM 包，迁移 SuperSplat 的 SVO 查询、碰撞步行/飞行、跳跃、点击导航及分层位置查询；不依赖高斯渲染插件、Collider、NavMesh、Unity CharacterController 或新增 Web worker。

[English / API](README.md) · [第三方声明](ThirdParty/NOTICE.md) · [更新记录](CHANGELOG.md)

## 参考版本与能力边界

基线是 SuperSplat Viewer **1.43.3**，提交 `453059cefd395e51444188a9909df0b617e3b819`。保留上游 MIT 许可及版权。

- 射线使用 AABB + voxel DDA + octree 占据；支持实心内部起点和查找出口。
- 球和数据 Up 方向胶囊采用迭代穿透推出。法线是占据采样估计，不是 GLB 三角形法线。
- 步行固定 `1/60 s` 子步，最多 10 步；累积显示帧输入、插值显示姿态，五射线探地并用弹簧阻尼跟随。
- 默认总高 1.5 m、半径 .2 m、眼高 1.3 m、悬浮 .2 m、跳跃初速 4 m/s、重力 9.8 m/s²。长按跳跃不会连续自动跳，需释放再按。
- 点击生成同一 motor 的转向/前进输入；小于 .5 m 到达，低于 .6 m/s 持续 .2 s 判受阻。**没有寻路、绕障、自动跳跃、标准坡度/台阶规则。**
- 积分后 overlap 推出，**不是 sweep/CCD**，不能保证高速和薄体素绝不穿透。onlyground 数据中未导出的墙体没有对应碰撞。
- **`Physics.Raycast` 不会命中 SVO**，请使用本包 API；不会产生 Rigidbody 的碰撞回调。本包不导入、生成或配置 proxy mesh（如 `.collision.glb`）的 MeshCollider、Rigidbody 等 Unity 物理碰撞；需要这类交互时，应另行配置 Unity 物理系统。
- Ready 表示数据可用，不保证角色已接入真实碰撞。**Held** 是上游的合成地板容错，**Engaged** 才是 SVO 已接入。附近没有地面或出生位置嵌入时暂缓碰撞属于碰撞接入行为。

## 安装

目标环境为 Unity **6000.3**。可选择以下任一方式，不需要在 UPM registry 中按包 ID 搜索：

- **从本 Git 仓库安装：** 在 Unity 的 **Window > Package Manager > + > Install package from git URL** 中输入：

  ```text
  https://github.com/RuyeRuye/UnitySplatCollision.git
  ```

  包位于仓库根目录，无需 `?path=`。在 URL 后附加 `#<tag或commit>` 可固定已发布版本。
- **嵌入包：** 将仓库内容放入工程的 `Packages/SplatCollision/`，确保 `package.json` 直接位于该目录，并保留包内 `.meta`。工程外的本地 checkout 也可通过 **Install package from disk** 选择其 `package.json`。

## 导出碰撞数据

导入 Unity 前，先使用 [splat-transform](https://github.com/playcanvas/splat-transform) 将高斯模型导出为 SVO 碰撞数据。参见官方[碰撞生成指南](https://developer.playcanvas.com/user-manual/splat-transform/collision/)和[体素格式说明](https://developer.playcanvas.com/user-manual/splat-transform/voxel-format/)。输出文件名使用 `.voxel.json` 时会同时生成对应的 `.voxel.bin`；本包只需要这两个文件，无需 `--collision-mesh` 生成的 `.collision.glb`。参数以安装版本的 `splat-transform --help` 为准。

### 朝向、单位与种子

**先对齐模型，再执行填充和挖空。** 模型语义上的“上方”必须朝向处理坐标的 **+Y**：地面填充沿 Y 轴、以 XZ 为水平面，挖空形体也沿 Y 轴直立；工具不会自动识别重力方向。需要时先在建模工具中烘焙旋转，或用 splat-transform 的 `--rotate` 修正输入。只在 Unity 中旋转 Root 不能修复沿错误方向生成的填充结果。渲染模型与碰撞数据须使用一致的导出变换，并在 Unity 中保持对应映射。

以下参数以 **1 数据单位 = 1 m** 为前提；若数据未按米标定，应先统一缩放或换算全部长度。`--seed-pos x,y,z` 使用处理后的模型坐标，放在目标可通行区域的内部空处。挖空以该点附近作为形体中心搜索，不是脚底或相机眼睛坐标：可从地面以上约挖空高度的一半开始，并为体素取整留出净空。室内选房间中央，室外选人可站立位置上方的身体中心；避免墙内、地面下和网格外，并检查导出日志中的种子阻塞/越界警告。

### 参数建议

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

## Unity Editor 配置

1. 保留成对的 `scene.voxel.json` 与 `scene.voxel.bin`；BIN 没有自描述头，不能只给 BIN。
2. 在 Project 选中 JSON，使用 **Assets > Splat Collision > Create Source From Voxel JSON**。产生的 `.svocollision` 清单导入为 `SvoCollisionAsset`，不接管普通 JSON/BIN/GLB 导入器。
3. 添加 `SvoCollider`，绑定资产与公共 Root。选中组件对象或 Root，在 SceneView 查看碰撞叠加；Show When Unselected 可保持显示。
4. 添加 `SvoCharacterController`，绑定碰撞源和 **Eye Transform（眼睛，不是脚底）**。停用其它写入该 Transform 的移动器。
5. 按需添加 `SvoClickToMove`、`SvoPlayerInput` 并绑定。可以不用 Mono 包装，直接使用数值 API。

清单保存 JSON 和 BIN **各自的资产 GUID**。只在 importer 的一处绑定面板修改，然后使用 Unity **Apply/Revert**；资产面板只显示数据统计。编辑字段不会立即写清单：

```json
{ "metadataGuid": "<JSON资产GUID>", "binaryGuid": "<BIN资产GUID>",
  "metadataHint": "scene.voxel.json", "binaryHint": "scene.voxel.bin" }
```

GUID 是唯一定位依据，路径仅供阅读，缺失时不按同名文件回退。源移动/改名保持关联；删除后以相同文件名重新创建、但 GUID 不同时必须重绑。不支持基于文件名的旧清单；此类清单需要重新创建或按 GUID 重新绑定。

导入 SO **序列化完整 JSON 和 packed bytes**，不是 Player 的路径索引。Player 引用该资产即可使用，不需要原始文件或 StreamingAssets；干净 Editor 重导入仍需要源资产，不能把缓存当备份。普通 JSON/BIN 导入器不受影响。

GPU words 按 Data 引用共享，source/SceneView/坐标映射各自保留输出。64 KiB 复用上传替代整份 uint[]，静止视图复用 dispatch；关闭视图、隐藏/移除源、重载时回收。完整叠加仍只在 Editor；不支持 compute 时使用有界局部线框；不提供 Player overlay 或 MeshCollider。

## 坐标与 Root

`WorldFromRaw = Root × Calibration × AxisMap × VersionCorrection`。

- 缺 version 或 1.0：原始 X/Y 翻转；1.1 不需要。Core 已修正，调用方不可再重复修正。
- 默认 SuperSplat Y-up → Unity 预设是 **Flip Z**；RawUnity 不做额外手性映射。支持偏移、旋转、统一单位比例与自定义有符号轴。
- Root 的完整祖先矩阵只能平移、旋转、正统一缩放；拒绝非均匀、剪切和意外反射。显式 AxisMap 允许反射，自定义轴必须恰好用遍 XYZ。
- Unity 查询的距离、半径和总高是世界单位；胶囊沿映射后的数据 Up，不强制世界 Y。
- 角色和目标保留 canonical 局部状态；Root 平移/旋转时随场景移动，不重建树。统一缩放变化重算世界尺寸并重新确认接地。Root 销毁后停止，必须显式重新 ConfigureRoot，不能静默回退世界坐标。
- 非 Mono `SvoCollisionInstance` 接受 world-from-**canonical** 矩阵，不要传入已经重复版本修正的 raw 矩阵。相机旋转由 forward/up 重建，反射矩阵不能直接转 Quaternion。

## Core 组织与 API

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

## 运行时、输入与 POI

```csharp
await source.LoadAsync(jsonUri, binUri, cancellationToken);
source.Raycast(worldRay, out var hit, maxDistance: 100f, exitSolid: true);
character.SetMoveInput(moveAxes);
character.AddLookDelta(lookDegrees); // X 向右，Y 向上；每帧消费一次
character.SetJumpHeld(jumpHeld);
clickToMove.TryNavigate(worldRay);
character.SetPaused(uiOpen);
character.TryTeleport(new Pose(worldEyePosition, worldRotation));
```

- 同步入口：`SvoCollisionLoader.Load/LoadFile`、`SvoCollisionData.FromBytes/Read`；非 Mono Unity 查询用 `SvoCollisionInstance`。
- Unity `ResolveCapsule` 是**总高度**；Core `QueryCapsule` 是**内部线段 halfHeight**，不可混淆。
- 手动调度关闭 UpdateAutomatically 后自行 Tick。Core `SvoWalkInput.FromAxes` 从轴值生成帧位移输入；直接写 MoveRight/MoveForward 时它们是 delta，不是速度。
- async Unity API 从主线程调用。原生平台读本地文件；HTTP/Web/Android StreamingAssets 使用 UnityWebRequest。Player 不能凭 Editor 的 Assets 路径读取文件；远程 Web 的 JSON/BIN 都需正确 CORS。
- 替换请求取消旧请求；禁用、卸载、销毁取消下载；旧结果不能提交。完整校验后原子替换，失败保留旧数据并报告 Failed/LastError，调用方处理异常。Loading 时组件暂停查询与漫游。
- 输入适配器并入 `SplatCollision.Unity`；不安装 Input System 仍可使用 Core 和其它 Unity API。
- Browse 默认：WASD/方向键，Space，Shift 加速、Ctrl 减速；左拖动视角，短点击行走。FirstPerson 通过 SetMode 开启锁鼠标，此时普通点击不行走；Esc 回 Browse。Web 锁鼠标需用户手势。
- 宿主通过 `IsPointerBlocked` 委托阻止 UI 点击穿透，通过 SetUiMode/ResumeNavigation 暂停/恢复。包不引用 UGUI 或具体业务 UI。
- POI 传送应调用 TryTeleport，取消旧目标、清速度/插值并重新接地。不要与旧移动器同时改相机。

## 测试与样例

Package Manager 的 **Basic Roaming** 样例使用合成 packed SVO 和简单可见房间，不携带真实街区、高斯插件或 GLB。导入后在空场景添加 SvoBasicRoaming 即可。

Tests 包含上游固定版本 golden fixture、二进制/映射契约测试和 PlayMode 生命周期测试。从包目录执行以下命令，可重新生成参考数据并运行检查：

```sh
node Tools~/Reference/generate.mjs <supersplat-viewer路径> Tests/Fixtures/upstream-1.43.3.json
DOTNET_CLI_TELEMETRY_OPTOUT=1 dotnet run --project Tools~/CoreChecks/CoreChecks.csproj -- Tests/Fixtures/upstream-1.43.3.json
```

生成器校验提交并运行未修改的上游 TypeScript，仅对 PlayCanvas 数值类型边界使用 shim。CoreChecks 使用 .NET 10，不参与 Unity 编译。数值 fixture、Unity 生命周期测试与 Native/Web smoke 分别覆盖不同层次；fixture 不包含 Fly 逐帧序列。已执行测试数量、平台版本、测量和未覆盖范围记录在使用本包的工程验证文档中。

## 内存所有权与加载

- `FromBytes` / `CopyFrom(byte[]/ReadOnlyMemory<byte>/ReadOnlySpan<byte>)` 默认复制一次到最终存储，隔离调用者后续修改。
- `TakeOwnership(byte[])` 校验但不复制；调用者放弃所有修改、池归还权利。
- `Borrow(ReadOnlyMemory<byte>)` 只支持数组背书，保留切片与偏移（包括非对齐切片），不复制。**所有可写别名必须始终不变，全部消费者结束前不能还池。readonly 不等于 immutable。** 不接受无法延长生命周期的 disposable MemoryManager。
- Unity `Load(json, NativeArray<byte>)` / `.ReadOnly` 同步直接复制一次到 Core 最终存储，不先 ToArray。返回后可 Dispose 输入；失败也不释放调用者内存。不提供长期 Native 指针借用。
- `PackedBytes` 是不分配的只读视图；某个 collider.Unload 不会销毁其它用户共享的数据。
- 文件异步直接填最终精确长度数组；Native HTTP/Android 使用复用 64 KiB DownloadHandlerScript 分块。Web 使用 DownloadHandlerBuffer，取其 managed `data` 数组作为最终 Core 存储。引擎完整响应缓冲、浏览器缓冲可能与最终数组共存；进度/Content-Length 超限会中止，但**不能据此保证浏览器/引擎的硬内存峰值上限**。这不是端到端零拷贝。
- 异步 JSON 上限 1 MiB，BIN 上限 256 MiB；检查精确长度、EOF 和结构。bitset validator 分帧校验，不新增 worker。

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

`OverlapsSphere/OverlapsCapsule` 首个严格几何穿透即返回，相切为 clear；`Check*` 使用 resolver 的有效推出阈值，与 motor 的碰撞检查一致。

## 出生调整、碰撞飞行与标记

- Walk/Fly 的 AdjustSpawn 默认 true；首次进入、数据替换、重启用和尺寸/单位变化时应用，普通 Tick 不重复出生调整。false 跳过 Walk 的 StandOnFloor/Fit 或 Fly 的自由球心搜索，保留进入姿态，但仍真实判断 Held/Engaged；之后正常运动仍可能改变位置。
- Core Walk 的 Enter 提供显式 bool 调整参数重载。TryTeleport(pose) 使用默认调整行为；TryTeleport(pose,false) 仅为本次操作禁用调整，先验证整个 pose 再修改状态。
- 添加 SvoFlyController / SvoClickToFly / SvoRoamingController；协调组件保证单一 Eye writer，切换时取消双方目标、清输入/残留运动。UI 暂停和 POI 传送应经过当前模式。`TrySetMode(SvoRoamingMode.Fly)` 与 Browse/FirstPerson 鼠标模式正交。
- Fly 使用 .2 m 相机球体、完整 forward/right/up，无重力，按显示帧执行，不套步行固定步进。SvoSphereMover 是 9 射线近似 sweep、.001 m skin、最多 3 次滑动、sphere resolve 和 last-clear 回退，**不是精确球体 CCD**。
- Fly 出生在三倍半径范围按体素步长、Chebyshev 壳搜索自由球心；极端体素比例有内部预算，失败 Held。迟到碰撞处于内部时先暂缓，飞到 clear 后再 Engaged，不强制远距离传送。
- SvoFlySource 三维转向、加减速、FOV 停靠 .75–4 m，低于 .25 m/s 持续 .5 s 停止受阻导航，无寻路。WASD/QE 三维飞行有 .992/.993 键盘加减速阻尼，Shift×4 / Ctrl×.25；Walk 保留 ×2/×.5。
- 双方 MarkerStyle 可配置显示、颜色/alpha、世界半径、线宽、法线偏移；运行时修改下一次绘制生效，非法值隐藏。内部共用 48 点单位圆、复用数组和批量 SetPositions；静止时不重算，不暴露分段数等调优预算。

CPU 查询复用局部 packed reader/叶区；均匀区省略占据读取，但射线仍逐边界累加，以保持浮点分组、Z/Y/X 并列顺序和 raw 出口 voxel。映射按真实矩阵、Root 身份、mapping 身份和全部字段失效，缓存 inverse/raw/bounds，包含同帧修改及非法恢复。测试程序集仅在 Test Framework 安装时启用，不强制 NUnit/Input System。性能取决于平台与工作负载，测量结果见使用本包的工程验证记录。

## 运行时模式、出生点与开阔空间

`SvoRoamingController.Mode` 返回已成功应用的模式。API `TrySetMode` 和 Play 中 Inspector 修改共用切换流程；序列化请求在输入 Update 前应用。切换取消旧目标/输入/运动，只保留一个 Eye 写入者，继承暂停，并保留姿态到下一次碰撞准备，不重新执行自动出生调整。重复相同模式不重置速度。视角仍是沿映射 Up 的 yaw/pitch，不是自由滚转相机。

`ActiveController`（`ISvoRoamingController`）和 `ActiveNavigation`（`ISvoNavigation`）提供统一生命周期；Walk/Fly 各自 motor、输入轴与积分方式仍独立。Reset/Awake/Configure 只填明确的本地空引用，不覆盖手动设置、不全场景扫描。碰撞源或相机有歧义时仍须手动配置。

点击移动速度为“目标业务倍率 × 控制器 SpeedMultiplier × 当前输入倍率”，每帧只组合一次。导航途中按/放 Shift/Ctrl 即可改变速度，不固定为点击当帧的键值，不重建目标或重置转向/制动；飞行不会通过事后放大位移来破坏刹车和 FOV 停靠。

```csharp
roaming.TrySetMode(SvoRoamingMode.Fly);
roaming.ActiveNavigation?.TryNavigateTo(worldPoint, worldNormal);
roaming.CaptureSpawn(); // 初始化后显式替换共同出生点，可不调用
bool restored = roaming.TryResetToSpawn(); // 精确恢复，不自动另找位置
// roaming.TryResetToSpawn(adjustPosition: true); // 显式选择重新出生调整
```

共同初始出生点保存绑定 source 的 canonical 位置/yaw/pitch；POI、模式切换及 data revision 不覆盖。相同 Root 平移/旋转/统一缩放后随之映射；换 source 后原出生坐标失效，需显式重新捕获。reset 重新判断 Held/Engaged，不恢复旧速度、跳跃 latch、last-clear 或合成地板，保留 UI 暂停。独立 Walk/Fly 也有相同出生 API。`TryInitialize()` 可在暂停期间只初始化、不推进时间。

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

`SvoPlayerInput` 位于 `SplatCollision.Unity`，仅在 Input System 包版本宏与 `ENABLE_INPUT_SYSTEM` 同时存在时编译；使用它需要将 Active Input Handling 设为 **Input System Package (New)** 或 **Both**。程序集按名称引用可选的 `Unity.InputSystem`；Unity 6000.3 会跳过不存在的名称引用，不会因此把 Input System 变为必需包。

包内源文件通过解析后的物理位置读取。Git/registry 安装包只读；需要修改绑定时，将 `.svocollision` 清单建在 Assets 下，不写入 Library/PackageCache。绑定校验或写入失败时保留未应用的草稿，Revert 恢复已保存的绑定。

SO 内没有序列化的 JSON/BIN Object 引用。GUID 导入依赖本身不等于 Player 对源文件的引用；但源文件另被场景引用、位于 Resources/StreamingAssets/Addressables，或多个不同 SO 各自嵌同源数据，仍可能重复。本包不提供跨资产全局去重，具体构建以验证记录中的 build report 为准。单 JSON 的 `LoadFile(path)`、`LoadAsync(url)` 会推导 `.voxel.bin` 并保留 URL query/fragment；非标准命名使用显式 BIN 参数。不提供 GLB 加载或 PhysX 漫游后端。

[上游文件/方法对应与维护边界](ThirdParty/PORTING.md)：区分行为移植、C#/Unity 适配、性能重排和本包新增能力。
