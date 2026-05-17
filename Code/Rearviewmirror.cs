using Sandbox;
using Sandbox.Rendering;

/// <summary>
/// 后视镜组件 — 使用 CameraComponent + RenderTexture 实现车辆后视镜效果。
/// 创建一个独立的相机从车辆后方渲染画面，输出到 RenderTexture，
/// 然后通过 Scene.Camera.Overlay 在玩家 UI 上绘制画中画后视镜。
/// 
/// 用法：
/// 1. 将此组件挂载到车辆 GameObject 上
/// 2. 调整 MirrorOffset 控制相机位置
/// 3. 调整 UIRect 控制后视镜在屏幕上的位置和大小
/// 4. 设置 RenderTag 为 "player" 可只显示玩家
/// </summary>
public sealed class Rearviewmirror : Component, Component.ExecuteInEditor
{
	#region 编辑器属性

	/// <summary>
	/// 后视镜位置索引（0-3），用于在编辑器中切换不同的镜子位置预设
	/// </summary>
	[Property, Range( 0, 3 ), Title( "镜子位置" ), Step( 1 )]
	public float MirrorPosition { get; set; } = 50;

	/// <summary>
	/// 后视镜相对于父级物体的位置偏移
	/// X = 前后方向（正=向前，负=向后）
	/// Y = 上下方向（正=向上）
	/// Z = 左右方向（正=向右）
	/// </summary>
	[Property, Title( "镜子偏移" )]
	public Vector3 MirrorOffset { get; set; } = new Vector3( 50, -3, 5 );

	/// <summary>
	/// 后视镜视野角度
	/// </summary>
	[Property, Range( 60, 120 ), Title( "视野角度" )]
	public float MirrorFOV { get; set; } = 90f;

	/// <summary>
	/// 渲染纹理宽度
	/// </summary>
	[Property, Range( 128, 1024 ), Title( "纹理宽度" )]
	public int TextureWidth { get; set; } = 512;

	/// <summary>
	/// 渲染纹理高度
	/// </summary>
	[Property, Range( 64, 512 ), Title( "纹理高度" )]
	public int TextureHeight { get; set; } = 256;

	/// <summary>
	/// 每 N 帧更新一次后视镜相机位置。1 = 每帧更新，2 = 隔帧更新，以此类推。
	/// 值越大性能越好但画面更新越慢，值越小越流畅但消耗性能。
	/// </summary>
	[Property, Range( 1, 10 ), Title( "更新帧间隔" )]
	public int UpdateFrameInterval { get; set; } = 1;

	/// <summary>
	/// 只渲染带有这些标签的物体，其余部分透明。
	/// 多个标签用逗号分隔，例如 "player,light"。
	/// 需要确保光源也包含在标签中，否则玩家会因无光照变黑。
	/// 留空则渲染全部内容。
	/// </summary>
	[Property, Title( "渲染标签" )]
	public string RenderTags { get; set; } = "player,light";

	/// <summary>
	/// 排除带有这些标签的物体（不渲染）。
	/// 多个标签用逗号分隔，例如 "viewmodel,firstperson"。
	/// 用于排除第一人称胳膊/武器等不应出现在后视镜中的物体。
	/// 留空则不排除任何物体。
	/// </summary>
	[Property, Title( "排除标签" )]
	public string ExcludeTags { get; set; } = "viewmodel";

	/// <summary>
	/// 是否逆向：启用时摄像头看向玩家背面（后方），禁用时看向玩家正面（前方）
	/// </summary>
	[Property, Title( "逆向模式" )]
	public bool Reverse { get; set; } = true;

	/// <summary>
	/// 摄像头水平旋转角度（度），负值=向左旋转，正值=向右旋转
	/// </summary>
	[Property, Range( -90, 90 ), Title( "旋转角度" )]
	public float RotationAngle { get; set; } = 0f;

	/// <summary>
	/// 后视镜在屏幕上的位置和大小（像素坐标）
	/// </summary>
	[Property, Title( "UI 位置" )]
	public Rect UIRect { get; set; } = new Rect( 10, 10, 320, 180 );

	/// <summary>
	/// 是否启用后视镜 UI 绘制
	/// </summary>
	[Property, Title( "启用 UI" )]
	public bool EnableUI { get; set; } = true;

	/// <summary>
	/// 后视镜边框颜色
	/// </summary>
	[Property, Title( "边框颜色" )]
	public Color BorderColor { get; set; } = Color.Gray;

	/// <summary>
	/// 后视镜边框宽度
	/// </summary>
	[Property, Range( 0, 10 ), Title( "边框宽度" )]
	public float BorderWidth { get; set; } = 0.2f;

	#endregion

	#region 运行时引用

	/// <summary>
	/// 后视镜相机组件
	/// </summary>
	public CameraComponent MirrorCamera { get; set; }

	/// <summary>
	/// 后视镜渲染目标纹理
	/// </summary>
	public Texture MirrorTexture { get; set; }

	/// <summary>
	/// 后视镜相机的 GameObject
	/// </summary>
	private GameObject _cameraGameObject;

	/// <summary>
	/// 帧计数器，用于按帧间隔更新
	/// </summary>
	private int _frameCounter = 0;

	/// <summary>
	/// 防止重复初始化的标志位
	/// </summary>
	private bool _isInitialized = false;

	/// <summary>
	/// 全局共享的 Mirror Camera GameObject，所有实例共用同一个
	/// </summary>
	private static GameObject _sharedCameraGameObject;

	/// <summary>
	/// 全局共享的 Mirror Camera 组件
	/// </summary>
	private static CameraComponent _sharedMirrorCamera;

	/// <summary>
	/// 全局共享的 Mirror Texture
	/// </summary>
	private static Texture _sharedMirrorTexture;

	#endregion

	#region 生命周期

	protected override void OnStart()
	{
		// 每次触发时初始化后视镜
		EnableMirror();
		Log.Info( "🔍 后视镜已激活！" );
	}

	protected override void OnDestroy()
	{
		DisableMirror();
	}

	private void EnableMirror()
	{
		if ( _isInitialized )
			return;

		_isInitialized = true;

		// 创建后视镜相机（如果已存在则复用）
		CreateMirrorCamera();

		// 创建渲染纹理（如果已存在则复用）
		CreateMirrorTexture();

		// 立即更新一次相机位置，确保初始位置正确
		UpdateMirrorCamera();
	}

	private void DisableMirror()
	{
		if ( !_isInitialized )
			return;

		_isInitialized = false;

		// 只有第一个创建的实例才负责清理共享资源
		if ( _cameraGameObject == _sharedCameraGameObject )
		{
			// 清理渲染纹理
			if ( _sharedMirrorTexture.IsValid() )
			{
				_sharedMirrorTexture.Dispose();
				_sharedMirrorTexture = null;
				MirrorTexture = null;
			}

			// 销毁相机 GameObject（会自动清理 CameraComponent）
			if ( _sharedCameraGameObject.IsValid() )
			{
				_sharedCameraGameObject.Destroy();
				_sharedCameraGameObject = null;
				_sharedMirrorCamera = null;
				_cameraGameObject = null;
			}
		}
	}

	protected override void OnUpdate()
	{
		// 按帧间隔更新：每 UpdateFrameInterval 帧更新一次后视镜相机位置
		// 这样更新速度与当前 FPS 同步，帧率越高更新越频繁
		_frameCounter++;
		if ( _frameCounter < UpdateFrameInterval )
			return;

		_frameCounter = 0;

		// 更新后视镜相机的位置和朝向
		UpdateMirrorCamera();
	}

	protected override void OnPreRender()
	{
		// 在每帧渲染前，在主相机的 Overlay 上绘制后视镜纹理
		if ( !EnableUI || !MirrorTexture.IsValid() )
			return;

		if ( !Scene.Camera.IsValid() )
			return;

		// 使用 Overlay 绘制（在所有内容之上），适合 HUD 元素
		var hud = Scene.Camera.Overlay;

		// 绘制后视镜纹理
		hud.DrawTexture( MirrorTexture, UIRect );

		// 绘制边框
		if ( BorderWidth > 0f )
		{
			hud.DrawRect( UIRect, Color.Transparent, default, new Vector4( BorderWidth ), BorderColor );
		}
	}

	#endregion

	#region 相机管理

	/// <summary>
	/// 创建后视镜相机
	/// </summary>
	private void CreateMirrorCamera()
	{
		// 如果已有共享的 Mirror Camera，直接复用
		if ( _sharedMirrorCamera.IsValid() )
		{
			MirrorCamera = _sharedMirrorCamera;
			_cameraGameObject = _sharedCameraGameObject;
			return;
		}

		// 获取玩家相机所在的 GameObject 作为父级
		// 这样后视镜相机就会生成到玩家的组件层级下，跟随玩家移动
		var playerCameraObj = Scene.Camera.IsValid() ? Scene.Camera.GameObject : GameObject;

		// 创建一个子 GameObject 来挂载相机，挂载到玩家相机物体下
		// 使用 Absolute 标志使相机不继承父级变换，我们自己手动控制位置
		_cameraGameObject = new GameObject( playerCameraObj, true, "Mirror Camera" )
		{
			Flags = GameObjectFlags.Absolute
		};

		// 保存到共享引用
		_sharedCameraGameObject = _cameraGameObject;

		// 添加 CameraComponent
		MirrorCamera = _cameraGameObject.AddComponent<CameraComponent>( true );
		_sharedMirrorCamera = MirrorCamera;
		MirrorCamera.Priority = -100;          // 低优先级，不干扰主相机
		MirrorCamera.IsMainCamera = false;     // 不是主相机
		MirrorCamera.FieldOfView = MirrorFOV;
		MirrorCamera.ZNear = 1;
		MirrorCamera.ZFar = 10000;
		MirrorCamera.ClearFlags = ClearFlags.All;  // 每帧清除颜色和深度缓冲区，防止上一帧残留
		MirrorCamera.BackgroundColor = Color.Transparent;

		// 使用渲染标签：只渲染带有指定标签的物体，其余部分透明
		// 多个标签用逗号分隔，例如 "player,light"
		// 需要确保光源也包含在标签中，否则玩家会因无光照变黑
		if ( !string.IsNullOrEmpty( RenderTags ) )
		{
			var tags = RenderTags.Split( ',' );
			foreach ( var tag in tags )
			{
				var t = tag.Trim();
				if ( !string.IsNullOrEmpty( t ) )
				{
					MirrorCamera.RenderTags.Add( t );
				}
			}
		}

		// 使用排除标签：不渲染带有这些标签的物体（如第一人称胳膊/武器）
		// 多个标签用逗号分隔，例如 "viewmodel,firstperson"
		if ( !string.IsNullOrEmpty( ExcludeTags ) )
		{
			var tags = ExcludeTags.Split( ',' );
			foreach ( var tag in tags )
			{
				var t = tag.Trim();
				if ( !string.IsNullOrEmpty( t ) )
				{
					MirrorCamera.RenderExcludeTags.Add( t );
				}
			}
		}

		// 默认禁用，等纹理创建好再启用
		MirrorCamera.Enabled = false;
	}

	/// <summary>
	/// 创建渲染目标纹理
	/// </summary>
	private void CreateMirrorTexture()
	{
		// 如果已有共享纹理，直接复用
		if ( _sharedMirrorTexture.IsValid() )
		{
			MirrorTexture = _sharedMirrorTexture;
			return;
		}

		// 创建 RenderTarget 纹理
		MirrorTexture = Texture.CreateRenderTarget(
			"mirror_view",
			ImageFormat.RGBA16161616F,
			new Vector2( TextureWidth, TextureHeight )
		);
		_sharedMirrorTexture = MirrorTexture;

		// 将纹理赋值给相机
		if ( MirrorCamera.IsValid() )
		{
			MirrorCamera.RenderTarget = MirrorTexture;
			MirrorCamera.Enabled = true;
		}
	}

	/// <summary>
	/// 更新后视镜相机的位置和朝向
	/// 后视镜相机跟随主相机（玩家头部）位置，从玩家头部后方观察
	/// </summary>
	private void UpdateMirrorCamera()
	{
		if ( !MirrorCamera.IsValid() )
			return;

		// 使用主相机（Scene.Camera）的位置作为参考点
		// 主相机通常位于玩家的头部位置
		if ( !Scene.Camera.IsValid() )
			return;

		// 获取主相机的变换（玩家的头部位置和朝向）
		var camPos = Scene.Camera.WorldPosition;
		var camRot = Scene.Camera.WorldRotation;

		// 计算后视镜相机位置：在主相机位置基础上偏移
		// MirrorOffset.x = 前后（负=向后）
		// MirrorOffset.y = 上下（正=向上）
		// MirrorOffset.z = 左右（正=向右）
		var worldPosition = camPos
			+ camRot.Forward * MirrorOffset.x
			+ camRot.Up * MirrorOffset.y
			+ camRot.Right * MirrorOffset.z;

		// 后视镜朝向：
		// - 逆向模式（Reverse=true）：看向玩家背面（后方），即 -camRot.Forward
		// - 正常模式（Reverse=false）：看向玩家正面（前方），即 camRot.Forward
		var lookDirection = Reverse ? -camRot.Forward : camRot.Forward;

		// 应用水平旋转（绕 Up 轴旋转）
		// RotationAngle 为角度值，使用 Rotation.FromAxis 绕世界 Up 轴旋转
		if ( RotationAngle != 0f )
		{
			var rotation = Rotation.FromAxis( Vector3.Up, RotationAngle );
			lookDirection = rotation * lookDirection;
		}

		// 更新相机变换
		MirrorCamera.WorldPosition = worldPosition;
		MirrorCamera.WorldRotation = Rotation.LookAt( lookDirection, Vector3.Up );
	}

	#endregion
}
