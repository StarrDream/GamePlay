using Minimap.Core;
using Minimap.Markers;
using UnityEngine;

namespace Minimap.Extras
{
    /// <summary>
    /// 小地图实体注册组件
    /// 职责：
    /// 1. 将场景中的 3D 物体注册为小地图上的一个 Marker
    /// 2. 管理该物体对应 Marker 的生命周期
    /// 3. 提供运行时刷新图标、颜色、旋转设置、Prefab 的接口
    /// 设计意图：
    /// - 我将“世界实体”和“小地图图标”的关系固定在这个组件里，避免业务层到处直接操作 Manager
    /// - 我允许在 Manager 初始化较晚时自动重试注册，降低场景启动顺序带来的脆弱性
    /// </summary>
    [DisallowMultipleComponent]
    public class MapEntity : MonoBehaviour
    {
        [Header("表现设置")] [Tooltip("指定特定的 Marker Prefab。不填时使用 MinimapManager 上的默认预制体")]
        public MapMarker customMarkerPrefab;

        public Sprite icon;
        public Color iconColor = Color.white;

        [Header("旋转设置")] [Tooltip("是否同步世界朝向到小地图图标")]
        public bool syncRotation = true;

        [Tooltip("用于修正素材默认朝向，例如箭头素材默认朝右时可填 -90")]
        public float rotationOffset = 0f;

        [Header("边界设置")] [Tooltip("超出小地图配置范围时，是否吸附到边缘")]
        public bool clampToBorder = true;

        [Tooltip("超出小地图配置范围时，是否直接隐藏图标。勾选后会优先于边缘吸附")]
        public bool hideOutOfBounds = false;

        [Header("主角设置")] [Tooltip("勾选后，该实体会作为小地图的玩家跟随目标")]
        public bool isMainPlayer = false;

        private MapMarker _myMarker;
        private bool _registerRequested;
        private bool _isRegistered;

        private void Awake()
        {
            _registerRequested = true;
        }

        private void Start()
        {
            TryRegister();
        }

        private void Update()
        {
            if (!_registerRequested)
            {
                return;
            }

            if (_isRegistered)
            {
                return;
            }

            TryRegister();
        }

        private void OnEnable()
        {
            _registerRequested = true;
        }

        private void OnDisable()
        {
            UnregisterMarker();
        }

        private void OnDestroy()
        {
            UnregisterMarker();
        }

        /// <summary>
        /// 主动注册到小地图系统
        /// 我保留公开入口，方便外部业务在对象池回收/复用后手动触发注册
        /// </summary>
        public void RegisterToMinimap()
        {
            _registerRequested = true;
            TryRegister();
        }

        /// <summary>
        /// 主动从小地图系统注销
        /// </summary>
        public void UnregisterFromMinimap()
        {
            _registerRequested = false;
            UnregisterMarker();
        }

        /// <summary>
        /// 运行时更新图标表现
        /// 适用于状态切换，例如敌对/友好、任务目标激活、Boss 进入狂暴状态
        /// </summary>
        public void UpdateIcon(Sprite newIcon, Color newColor)
        {
            icon = newIcon;
            iconColor = newColor;

            if (_myMarker == null)
            {
                return;
            }

            if (_myMarker.iconImage == null)
            {
                Debug.LogError(
                    $"[MapEntity] 更新图标失败: 物体 {name} 的 Marker 缺失 iconImage，marker={_myMarker.name}");
                return;
            }

            if (newIcon != null)
            {
                _myMarker.iconImage.sprite = newIcon;
            }

            _myMarker.iconImage.color = newColor;
        }

        /// <summary>
        /// 运行时更新旋转配置
        /// 适用于某些目标在不同状态下切换是否显示方向
        /// </summary>
        public void UpdateRotationSetting(bool shouldSyncRotation, float newRotationOffset)
        {
            syncRotation = shouldSyncRotation;
            rotationOffset = newRotationOffset;
            RebuildMarker();
        }

        /// <summary>
        /// 运行时更新边界显示规则
        /// </summary>
        public void UpdateBoundarySetting(bool shouldClampToBorder, bool shouldHideOutOfBounds)
        {
            clampToBorder = shouldClampToBorder;
            hideOutOfBounds = shouldHideOutOfBounds;
            RebuildMarker();
        }

        /// <summary>
        /// 运行时切换 Marker 预制体
        /// 适用于玩家载具状态切换、Boss 特殊形态切换、任务目标升级表现
        /// </summary>
        public void UpdateMarkerPrefab(MapMarker newPrefab)
        {
            customMarkerPrefab = newPrefab;
            RebuildMarker();
        }

        /// <summary>
        /// 运行时完整刷新注册
        /// 我选择直接重建，而不是尝试在旧实例上改所有参数，
        /// 因为 Prefab、旋转策略、边界策略可能同时变化，直接重建更稳定
        /// </summary>
        public void RebuildMarker()
        {
            UnregisterMarker();
            _registerRequested = true;
            TryRegister();
        }

        private void TryRegister()
        {
            if (!_registerRequested)
            {
                return;
            }

            MinimapManager manager = MinimapManager.Instance;
            if (manager == null)
            {
                return;
            }

            if (manager.mapConfig == null)
            {
                Debug.LogError(
                    $"[MapEntity] 注册失败: 物体 {name} 检测到 MinimapManager 存在，但 mapConfig 为空");
                return;
            }

            if (_myMarker != null)
            {
                _isRegistered = true;
                _registerRequested = false;
                BindMainPlayerIfNeeded(manager);
                return;
            }

            _myMarker = manager.Register(
                target: transform,
                prefabOverride: customMarkerPrefab,
                icon: icon,
                color: iconColor,
                syncRotation: syncRotation,
                clampToBorder: clampToBorder,
                hideOutOfBounds: hideOutOfBounds,
                rotationOffset: rotationOffset,
                isMainPlayer: isMainPlayer
            );

            if (_myMarker == null)
            {
                Debug.LogError(
                    $"[MapEntity] 注册失败: 物体 {name} 无法创建 Marker，customMarkerPrefab={customMarkerPrefab}, icon={icon}, color={iconColor}");
                return;
            }

            _isRegistered = true;
            _registerRequested = false;
            BindMainPlayerIfNeeded(manager);
        }

        private void BindMainPlayerIfNeeded(MinimapManager manager)
        {
            if (!isMainPlayer)
            {
                return;
            }

            if (manager == null)
            {
                Debug.LogError($"[MapEntity] 绑定主角失败: 物体 {name} 的 manager 为空");
                return;
            }

            if (manager.interaction == null)
            {
                Debug.LogError($"[MapEntity] 绑定主角失败: 物体 {name} 检测到 manager.interaction 为空");
                return;
            }

            manager.interaction.SetPlayerTarget(transform);
        }

        private void UnregisterMarker()
        {
            if (_myMarker == null)
            {
                _isRegistered = false;
                return;
            }

            MinimapManager manager = MinimapManager.Instance;
            if (manager == null)
            {
                Debug.LogError(
                    $"[MapEntity] 注销失败: 物体 {name} 销毁或禁用时 MinimapManager 不存在，marker={_myMarker.name}");
                _myMarker = null;
                _isRegistered = false;
                return;
            }

            manager.RemoveMarker(_myMarker);
            _myMarker = null;
            _isRegistered = false;
        }
    }
}