using Minimap.Core;
using StellarFramework;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Minimap.Interaction
{
    /// <summary>
    /// 小地图交互控制器
    /// 职责：
    /// 1. 统一处理三种小地图模式下的平移、旋转、缩放逻辑
    /// 2. 处理玩家拖拽输入，并在自由视角模式下维护内容边界
    /// 3. 对外暴露当前地图旋转角，供图标层做旋转补偿
    /// 设计意图：
    /// - 我将地图变换职责集中到这里，避免 Marker 再次解释模式，防止模式逻辑分散后失控
    /// - 我将旋转、缩放挂在 mapPivot，平移挂在 contentRoot，保持双节点解耦
    /// - 我引入了 Canvas 缩放因子计算，确保在不同分辨率下拖拽手感一致
    /// </summary>
    [DisallowMultipleComponent]
    public class MinimapInteraction : MonoBehaviour, IBeginDragHandler, IDragHandler, IScrollHandler
    {
        [Header("UI层级引用")] [Tooltip("负责旋转与缩放的枢轴节点，锚点和 Pivot 必须居中")]
        public RectTransform mapPivot;

        [Tooltip("负责平移的内容节点，作为 mapPivot 的子物体")]
        public RectTransform contentRoot;

        [Tooltip("用于计算可拖拽边界的视口节点，通常是带 Mask 的显示区域")]
        public RectTransform viewportRect;

        [Header("逻辑引用")] [Tooltip("玩家目标，用于玩家居中模式")]
        public Transform playerTarget;

        [Tooltip("用于确定朝向的参考对象。模式2下通常传主相机或玩家朝向节点")]
        public Transform referenceCamera;

        [Header("缩放设置")] public float minScale = 0.5f;
        public float maxScale = 3f;
        public float zoomStep = 0.2f;
        public float smoothSpeed = 15f;

        [Header("拖拽设置")] [Tooltip("是否对自由拖拽位置做边界限制")]
        public bool clampDragInView = true;

        [Tooltip("边界内缩像素，防止拖到极限时边缘贴死")] public float dragPadding = 0f;

        private bool _isFollowingPlayer = true;
        private float _currentScale = 1f;
        private float _targetScale = 1f;
        private Vector2 _targetContentPos = Vector2.zero;
        private Quaternion _targetPivotRot = Quaternion.identity;
        private Canvas _rootCanvas;

        /// <summary>
        /// 对外暴露当前地图的本地Z旋转角
        /// 我约定这个值是图标层唯一可信的地图旋转来源，避免多个类各自推导导致补偿错乱
        /// </summary>
        public float CurrentMapRotationZ
        {
            get
            {
                if (mapPivot == null)
                {
                    return 0f;
                }

                return NormalizeAngle180(mapPivot.localEulerAngles.z);
            }
        }

        private void Start()
        {
            if (mapPivot == null || contentRoot == null)
            {
                Debug.LogError(
                    $"[MinimapInteraction] 初始化失败: 物体 {name} 缺失关键引用，mapPivot={mapPivot}, contentRoot={contentRoot}");
                enabled = false;
                return;
            }

            if (viewportRect == null)
            {
                viewportRect = transform as RectTransform;
                if (viewportRect == null)
                {
                    Debug.LogError($"[MinimapInteraction] 初始化失败: 物体 {name} 缺失 viewportRect，且当前节点不是 RectTransform");
                    enabled = false;
                    return;
                }
            }

            if (referenceCamera == null && Camera.main != null)
            {
                referenceCamera = Camera.main.transform;
            }

            _rootCanvas = GetComponentInParent<Canvas>();

            _targetScale = Mathf.Clamp(_targetScale, minScale, maxScale);
            _currentScale = _targetScale;
            mapPivot.localScale = Vector3.one * _currentScale;
            _targetContentPos = contentRoot.anchoredPosition;

            LocatePlayer();
        }

        private void Update()
        {
            MapConfig config = MinimapManager.Instance != null ? MinimapManager.Instance.mapConfig : null;
            if (config == null)
            {
                return;
            }

            float dt = Time.deltaTime;
            CalculateTransformByMode(config);

            _currentScale = Mathf.Lerp(_currentScale, _targetScale, dt * smoothSpeed);
            mapPivot.localScale = Vector3.one * _currentScale;
            mapPivot.localRotation = Quaternion.Lerp(mapPivot.localRotation, _targetPivotRot, dt * smoothSpeed);
            contentRoot.anchoredPosition =
                Vector2.Lerp(contentRoot.anchoredPosition, _targetContentPos, dt * smoothSpeed);
        }

        private void CalculateTransformByMode(MapConfig config)
        {
            if (config == null)
            {
                Debug.LogError($"[MinimapInteraction] 计算失败: 物体 {name} 的 config 为空");
                return;
            }

            switch (config.mode)
            {
                case MinimapMode.PlayerCenter_FixedNorth:
                    CalculatePlayerCenterFixedNorth(config);
                    break;
                case MinimapMode.PlayerCenter_RotateMap:
                    CalculatePlayerCenterRotateMap(config);
                    break;
                case MinimapMode.FreeCamera_FixedNorth:
                    CalculateFreeCameraFixedNorth(config);
                    break;
                default:
                    Debug.LogError($"[MinimapInteraction] 计算失败: 物体 {name} 遇到未支持的地图模式，mode={config.mode}");
                    break;
            }

            if (clampDragInView && config.mode == MinimapMode.FreeCamera_FixedNorth)
            {
                _targetContentPos = ClampContentPosition(_targetContentPos);
            }
        }

        private void CalculatePlayerCenterFixedNorth(MapConfig config)
        {
            _targetPivotRot = Quaternion.identity;

            if (!_isFollowingPlayer)
            {
                return;
            }

            if (playerTarget == null)
            {
                return;
            }

            Vector2 playerMapPos = CoordinateMapper.WorldToMapPosition(playerTarget.position, config);
            _targetContentPos = -playerMapPos;
        }

        private void CalculatePlayerCenterRotateMap(MapConfig config)
        {
            if (referenceCamera != null)
            {
                float yaw = NormalizeAngle180(referenceCamera.eulerAngles.y);
                // 我修正了这里的旋转方向。Unity UI 的 Z 轴正向是逆时针。
                // 如果玩家面朝东方（Yaw=90），地图需要逆时针旋转90度，才能让东方朝上。
                _targetPivotRot = Quaternion.Euler(0f, 0f, yaw);
            }
            else
            {
                _targetPivotRot = Quaternion.identity;
            }

            if (!_isFollowingPlayer)
            {
                return;
            }

            if (playerTarget == null)
            {
                return;
            }

            Vector2 playerMapPos = CoordinateMapper.WorldToMapPosition(playerTarget.position, config);
            _targetContentPos = -playerMapPos;
        }

        private void CalculateFreeCameraFixedNorth(MapConfig config)
        {
            _targetPivotRot = Quaternion.identity;

            if (!_isFollowingPlayer)
            {
                return;
            }

            if (playerTarget == null)
            {
                return;
            }

            Vector2 playerMapPos = CoordinateMapper.WorldToMapPosition(playerTarget.position, config);
            _targetContentPos = -playerMapPos;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData == null)
            {
                Debug.LogError($"[MinimapInteraction] BeginDrag失败: 物体 {name} 收到空的 PointerEventData");
                return;
            }

            MapConfig config = MinimapManager.Instance != null ? MinimapManager.Instance.mapConfig : null;
            if (config == null)
            {
                Debug.LogError($"[MinimapInteraction] BeginDrag失败: 物体 {name} 未找到有效的 MapConfig");
                return;
            }

            if (config.mode != MinimapMode.FreeCamera_FixedNorth)
            {
                return;
            }

            _isFollowingPlayer = false;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData == null)
            {
                Debug.LogError($"[MinimapInteraction] Drag失败: 物体 {name} 收到空的 PointerEventData");
                return;
            }

            MapConfig config = MinimapManager.Instance != null ? MinimapManager.Instance.mapConfig : null;
            if (config == null)
            {
                Debug.LogError($"[MinimapInteraction] Drag失败: 物体 {name} 未找到有效的 MapConfig");
                return;
            }

            if (config.mode != MinimapMode.FreeCamera_FixedNorth)
            {
                return;
            }

            if (_currentScale <= 0.0001f)
            {
                Debug.LogError($"[MinimapInteraction] Drag失败: 物体 {name} 当前缩放非法，_currentScale={_currentScale}");
                return;
            }

            // 我引入了 Canvas 的 scaleFactor，防止在高分辨率屏幕下拖拽灵敏度失控
            float canvasScale = _rootCanvas != null ? _rootCanvas.scaleFactor : 1f;
            Vector2 delta = eventData.delta / (_currentScale * canvasScale);
            _targetContentPos += delta;

            if (clampDragInView)
            {
                _targetContentPos = ClampContentPosition(_targetContentPos);
            }
        }

        public void OnScroll(PointerEventData eventData)
        {
            if (eventData == null)
            {
                Debug.LogError($"[MinimapInteraction] Scroll失败: 物体 {name} 收到空的 PointerEventData");
                return;
            }

            if (eventData.scrollDelta.y > 0f)
            {
                OnZoomInClick();
                return;
            }

            if (eventData.scrollDelta.y < 0f)
            {
                OnZoomOutClick();
            }
        }

        public void SetPlayerTarget(Transform target)
        {
            if (target == null)
            {
                Debug.LogError($"[MinimapInteraction] 设置玩家目标失败: 物体 {name} 传入的 target 为空");
                return;
            }

            playerTarget = target;
            LocatePlayer();
        }

        /// <summary>
        /// 重新聚焦到玩家
        /// 我在这里显式恢复跟随状态，保证模式3在用户拖拽后仍然可以被外部按钮拉回到玩家中心
        /// </summary>
        public void LocatePlayer()
        {
            _isFollowingPlayer = true;
        }

        public void OnZoomInClick()
        {
            _targetScale = Mathf.Clamp(_targetScale + zoomStep, minScale, maxScale);
            _targetContentPos = ClampContentPosition(_targetContentPos);
        }

        public void OnZoomOutClick()
        {
            _targetScale = Mathf.Clamp(_targetScale - zoomStep, minScale, maxScale);
            _targetContentPos = ClampContentPosition(_targetContentPos);
        }

        private Vector2 ClampContentPosition(Vector2 targetPos)
        {
            if (!clampDragInView)
            {
                return targetPos;
            }

            if (viewportRect == null || contentRoot == null)
            {
                Debug.LogError(
                    $"[MinimapInteraction] 边界限制失败: 物体 {name} 缺失引用，viewportRect={viewportRect}, contentRoot={contentRoot}");
                return targetPos;
            }

            float viewportWidth = viewportRect.rect.width;
            float viewportHeight = viewportRect.rect.height;
            float contentWidth = contentRoot.rect.width;
            float contentHeight = contentRoot.rect.height;

            if (viewportWidth <= 0f || viewportHeight <= 0f)
            {
                Debug.LogError(
                    $"[MinimapInteraction] 边界限制失败: 物体 {name} 视口尺寸非法，viewport=({viewportWidth},{viewportHeight})");
                return targetPos;
            }

            if (contentWidth <= 0f || contentHeight <= 0f)
            {
                Debug.LogError(
                    $"[MinimapInteraction] 边界限制失败: 物体 {name} 内容尺寸非法，content=({contentWidth},{contentHeight})");
                return targetPos;
            }

            // 我修正了边界计算逻辑。anchoredPosition 是在父节点（缩放前）的本地坐标系下的。
            // 必须将视口尺寸反向缩放后，再与内容尺寸进行比较，才能得出正确的本地移动极限。
            float halfRangeX = Mathf.Max(0f,
                (contentWidth - viewportWidth / _targetScale) * 0.5f - dragPadding / _targetScale);
            float halfRangeY = Mathf.Max(0f,
                (contentHeight - viewportHeight / _targetScale) * 0.5f - dragPadding / _targetScale);

            targetPos.x = Mathf.Clamp(targetPos.x, -halfRangeX, halfRangeX);
            targetPos.y = Mathf.Clamp(targetPos.y, -halfRangeY, halfRangeY);

            return targetPos;
        }

        private float NormalizeAngle180(float angle)
        {
            while (angle > 180f)
            {
                angle -= 360f;
            }

            while (angle < -180f)
            {
                angle += 360f;
            }

            return angle;
        }
    }
}