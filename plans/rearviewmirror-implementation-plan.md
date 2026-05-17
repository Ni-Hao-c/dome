# Rearviewmirror 后视镜组件 — 实现计划（v2）

## 概述

在 s&box 项目中实现车辆后视镜功能。核心思路是使用 `CameraComponent` 创建一个从后视镜位置出发的相机，将其渲染到 `RenderTexture`，然后映射到镜面模型上。

## 现有代码分析

### [`Code/Rearviewmirror.cs`](../Code/Rearviewmirror.cs)
- 继承自 `Component`，是一个 s&box 组件
- 已有 `MirrorPosition` 属性（Range 0-3，步进 1），用于控制镜子位置
- 已有 `LocalPlayer` 引用，在 `OnStart` 中通过 `Player.FindForConnection(Connection.Local)` 获取
- `OnUpdate` 方法为空 — 需要实现核心逻辑

### [`Assets/entity/my_entity.prefab`](../Assets/entity/my_entity.prefab)
- 预制体名为 "my_entity"，Title 标注为 "增加一个后后视镜"
- 包含一个子对象 "Object"
- 当前没有关联任何自定义组件

## 基于 API 调研的实现方案

### 关键 API 参考

参考了 [`PlaneReflection.cs`](d:/sbox/sbox-scenestaging-main/Code/WorkInProgress/PlaneReflection.cs) 的官方实现：

```csharp
// 创建相机
var go = new GameObject( GameObject, true, "Reflections Camera" )
{
    Flags = GameObjectFlags.Absolute
};
ReflectionCamera = go.AddComponent<CameraComponent>( true );
ReflectionCamera.Priority = -100;
ReflectionCamera.IsMainCamera = false;
ReflectionCamera.RenderExcludeTags.Add( "reflection" );
ReflectionCamera.RenderExcludeTags.Add( "debugoverlay" );
ReflectionCamera.Enabled = false;

// 创建 RenderTarget
Texture.CreateRenderTarget( "reflect", ImageFormat.RGBA16161616F, size )
```

### CameraComponent 关键属性（来自 api.json）

| 属性 | 类型 | 说明 |
|------|------|------|
| `FieldOfView` | float (1-179) | 视野角度 |
| `ZNear` | float (1-1000) | 近裁剪面 |
| `ZFar` | float (1-100000) | 远裁剪面 |
| `Priority` | int (1-16) | 渲染优先级 |
| `IsMainCamera` | bool | 是否为主相机 |
| `RenderExcludeTags` | TagSet | 排除渲染的标签 |
| `RenderTags` | TagSet | 仅渲染的标签 |
| `RenderTarget` | Texture | 渲染目标纹理 |
| `RenderTexture` | RenderTextureAsset | 渲染纹理资源 |
| `Viewport` | Vector4 (0-1) | 视口大小 |
| `BackgroundColor` | Color | 背景色 |
| `Orthographic` | bool | 是否正交投影 |
| `EnablePostProcessing` | bool | 是否启用后处理 |

### 实现步骤

#### 步骤 1：扩展 Rearviewmirror 组件属性

在 `Rearviewmirror.cs` 中添加以下属性：

| 属性名 | 类型 | 默认值 | 说明 |
|--------|------|--------|------|
| `MirrorCamera` | `CameraComponent` | — | 后视镜相机引用 |
| `MirrorTexture` | `Texture` | — | 渲染目标纹理 |
| `MirrorRenderer` | `ModelRenderer` | — | 镜面模型渲染器 |
| `MirrorOffset` | `Vector3` | `(0, 2, -3)` | 后视镜相对于车辆的位置偏移 |
| `MirrorFOV` | `float` | `90` | 后视镜视野角度 |
| `TextureWidth` | `int` | `512` | 渲染纹理宽度 |
| `TextureHeight` | `int` | `256` | 渲染纹理高度 |
| `UpdateInterval` | `float` | `0.033` (≈30fps) | 更新间隔（性能优化） |
| `ExcludeTag` | `string` | `"player"` | 排除渲染的标签 |

#### 步骤 2：实现后视镜相机生命周期

**OnStart 阶段：**
1. 创建子 GameObject 用于后视镜相机
2. 添加 `CameraComponent` 并配置：
   - `IsMainCamera = false`
   - `Priority = -100`（低优先级，不干扰主相机）
   - `ZNear = 5`, `ZFar = 10000`
   - `FieldOfView = MirrorFOV`
   - `EnablePostProcessing = false`
   - 添加排除标签到 `RenderExcludeTags`
3. 创建 `RenderTexture`：
   ```csharp
   MirrorTexture = Texture.CreateRenderTarget(
       "mirror_view", 
       ImageFormat.RGBA16161616F, 
       new Vector2(TextureWidth, TextureHeight)
   );
   ```
4. 将纹理赋值给相机：`MirrorCamera.RenderTarget = MirrorTexture`
5. 获取镜面 `ModelRenderer` 引用

**OnDestroy 阶段：**
1. 清理 `MirrorTexture`（调用 `Dispose()`）
2. 销毁相机子 GameObject

#### 步骤 3：实现后视镜视角更新逻辑

**OnUpdate 阶段：**
1. 使用计时器控制更新频率（`TimeSince`）
2. 计算后视镜在世界空间中的位置：
   - 基于父级 GameObject 的位置 + `MirrorOffset`（考虑父级旋转）
3. 计算后视镜的朝向：
   - 朝向 = 父级 GameObject 的 `WorldRotation.Backward`（即车辆后方）
   - 或者使用 `WorldRotation.Forward * -1`
4. 更新 CameraComponent 的 `WorldPosition` 和 `WorldRotation`
5. 可选：跟随主相机视角做细微调整

#### 步骤 4：实现材质映射

1. 在 `OnStart` 中获取镜面 `ModelRenderer`
2. 创建一个材质实例，将 `MirrorTexture` 作为纹理输入
3. 应用到 `ModelRenderer` 的材质上

#### 步骤 5：优化与裁剪

1. **排除玩家自身** — 使用 `RenderExcludeTags` 排除玩家标签
2. **性能优化** — 降低纹理分辨率，限制更新帧率
3. **多玩家兼容** — 每个客户端只渲染自己的后视镜

#### 步骤 6：更新 Prefab

在 `my_entity.prefab` 的 Components 中添加 `Rearviewmirror` 组件引用，配置默认属性值。

## 代码结构

```
Code/
├── Rearviewmirror.cs          # 主组件（需修改）
```

## 依赖的 s&box API

- `CameraComponent` — `GameObject.AddComponent<CameraComponent>()`
- `Texture.CreateRenderTarget()` — 创建渲染目标
- `ModelRenderer` — 模型渲染器组件
- `Player.FindForConnection()` — 获取本地玩家
- `Connection.Local` — 本地连接
- `RenderExcludeTags` — 排除特定标签的物体

## 注意事项

1. CameraComponent 需要手动创建子 GameObject 来挂载
2. RenderTexture 需要手动管理生命周期（Dispose）
3. 后视镜相机应排除玩家自身的渲染层
4. 考虑性能：后视镜不需要每帧渲染，可以每 2-3 帧更新一次
5. 使用 `GameObjectFlags.Absolute` 让相机不继承父级变换
