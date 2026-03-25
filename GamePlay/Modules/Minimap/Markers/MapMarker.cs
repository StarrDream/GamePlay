using Minimap.Core;
using Minimap.Interaction;
using UnityEngine;
using UnityEngine.UI;

namespace Minimap.Markers
{
    /// <summary>
    /// 小地图图标控制器
    /// 职责：
    /// 1. 根据目标世界坐标更新 UI 坐标
    /// 2. 处理越界隐藏与边缘吸附
    /// 3. 根据当前地图旋转对图标进行补偿
    /// 设计意图：
    /// - 我不在这里重复实现地图平移与旋转逻辑，只消费 Manager 与 Interaction 暴露出来的运行时状态
    /// - 我显式区分主玩家与普通目标，解决模式2下主玩家不应继续参与世界朝向旋转的问题
    /// - 我修正了模式2的旋转补偿逻辑，避免子节点重复抵消父节点旋转导致的朝向死锁
    /// </summary>
    [DisallowMultipleComponent]
    public class MapMarker : MonoBehaviour
    {
        [Header("UI组件")] public Image iconImage;

        [Tooltip("可选：如果赋值，仅旋转此部分，例如视野扇形或方向箭头")]
        public RectTransform rotatingPart;

        [HideInInspector] public MapMarker originPrefab;

        private Transform _target;
        private MapConfig _config;
        private RectTransform _rt;
        private CanvasGroup _cg;

        private bool _syncRotation;
        private bool _clampToBorder;
        private bool _hideOutOfBounds;
        private bool _isMainPlayer;
        private float _rotationOffset;

        private bool _isInitialized;

        public bool IsValid => _target != null;

        #region 初始化与设置

        public void Initialize()
        {
            _rt = GetComponent<RectTransform>();
            if (_rt == null)
            {
                Debug.LogError($"[MapMarker] 初始化失败: 物体 {name} 缺失 RectTransform 组件");
                return;
            }

            _cg = GetComponent<CanvasGroup>();

            if (iconImage == null)
            {
                iconImage = GetComponent<Image>();
            }

            _isInitialized = true;
        }

        public void Setup(
            Transform target,
            MapConfig config,
            Sprite icon,
            Color color,
            bool syncRotation,
            bool clamp,
            bool hideOut,
            float rotationOffset,
            bool isMainPlayer)
        {
            if (!_isInitialized)
            {
                Initialize();
            }

            if (!_isInitialized)
            {
                Debug.LogError($"[MapMarker] Setup失败: 物体 {name} 初始化未完成");
                return;
            }

            if (target == null)
            {
                Debug.LogError($"[MapMarker] Setup失败: 物体 {name} 的 target 为空");
                return;
            }

            if (config == null)
            {
                Debug.LogError($"[MapMarker] Setup失败: 物体 {name} 的 config 为空，target={target.name}");
                return;
            }

            _target = target;
            _config = config;
            _syncRotation = syncRotation;
            _clampToBorder = clamp;
            _hideOutOfBounds = hideOut;
            _rotationOffset = rotationOffset;
            _isMainPlayer = isMainPlayer;

            if (iconImage != null)
            {
                if (icon != null)
                {
                    iconImage.sprite = icon;
                }

                iconImage.color = color;
            }

            if (_cg != null)
            {
                _cg.alpha = 1f;
            }

            gameObject.SetActive(true);
            transform.SetAsLastSibling();

            OnGameUpdate();
        }

        #endregion

        #region 运行时更新

        public void OnGameUpdate()
        {
            if (!_isInitialized)
            {
                Initialize();
            }

            if (!_isInitialized)
            {
                Debug.LogError($"[MapMarker] 更新失败: 物体 {name} 初始化未完成");
                return;
            }

            if (_target == null || _config == null)
            {
                return;
            }

            Vector3 worldPos = _target.position;
            Vector2 uiPos = CoordinateMapper.WorldToMapPosition(worldPos, _config);
            bool inBounds = CoordinateMapper.IsInBounds(worldPos, _config);

            if (!inBounds)
            {
                if (_hideOutOfBounds)
                {
                    SetAlpha(0f);
                    return;
                }

                if (_clampToBorder)
                {
                    uiPos = CoordinateMapper.ClampToBorder(uiPos, _config);
                    SetAlpha(1f);
                }
                else
                {
                    SetAlpha(1f);
                }
            }
            else
            {
                SetAlpha(1f);
            }

            _rt.anchoredPosition = uiPos;

            ApplyRotationCompensation();
        }

        public void Deactivate()
        {
            _target = null;
            ResetRotationState();
            gameObject.SetActive(false);
        }

        #endregion

        #region 旋转补偿

        private void ApplyRotationCompensation()
        {
            if (_config == null)
            {
                Debug.LogError($"[MapMarker] 旋转补偿失败: 物体 {name} 的 _config 为空");
                return;
            }

            float mapRotationZ = GetCurrentMapRotationZ();

            switch (_config.mode)
            {
                case MinimapMode.PlayerCenter_FixedNorth:
                    ApplyRotationForFixedNorthMode();
                    return;
                case MinimapMode.PlayerCenter_RotateMap:
                    ApplyRotationForRotateMapMode(mapRotationZ);
                    return;
                case MinimapMode.FreeCamera_FixedNorth:
                    ApplyRotationForFixedNorthMode();
                    return;
                default:
                    Debug.LogError($"[MapMarker] 旋转补偿失败: 物体 {name} 遇到未支持模式，mode={_config.mode}, target={_target}");
                    ResetRotationState();
                    return;
            }
        }

        private void ApplyRotationForFixedNorthMode()
        {
            if (_target == null)
            {
                Debug.LogError($"[MapMarker] 固定北向旋转失败: 物体 {name} 的 _target 为空");
                return;
            }

            // 固定北向模式下，地图根层不旋转，所以根节点保持 0。
            ApplyRootAngle(0f);

            if (_syncRotation)
            {
                float targetAbsoluteAngle = -_target.eulerAngles.y + _rotationOffset;
                ApplyRotatingAngle(targetAbsoluteAngle);
                return;
            }

            ApplyRotatingAngle(_rotationOffset);
        }

        private void ApplyRotationForRotateMapMode(float mapRotationZ)
        {
            if (_target == null)
            {
                Debug.LogError($"[MapMarker] 旋转地图模式失败: 物体 {name} 的 _target 为空，mapRotationZ={mapRotationZ}");
                return;
            }

            // 模式2下，整个 MarkersContainer 都跟着地图父层旋转。
            // 主玩家要想在屏幕上始终朝上，必须先由根节点反向抵消地图旋转，
            if (_isMainPlayer)
            {
                ApplyRootAngle(-mapRotationZ);
                ApplyRotatingAngle(_rotationOffset);
                return;
            }

            // 非主玩家在旋转地图模式下，根节点不做额外抵消，保持跟随地图父层即可。
            ApplyRootAngle(0f);

            if (_syncRotation)
            {
                // 我移除了 targetAbsoluteAngle - mapRotationZ 的错误补偿。
                // 因为目标作为地图的子节点，已经跟随地图旋转了，直接应用其绝对朝向即可正确反映相对方位。
                float targetAbsoluteAngle = -_target.eulerAngles.y + _rotationOffset;
                ApplyRotatingAngle(targetAbsoluteAngle);
                return;
            }

            // 如果不跟随自身旋转，为了让图标（如固定朝上的采集物）不随地图乱转，需要反向抵消地图旋转
            ApplyRotatingAngle(-mapRotationZ + _rotationOffset);
        }

        private float GetCurrentMapRotationZ()
        {
            if (MinimapManager.Instance == null)
            {
                return 0f;
            }

            MinimapInteraction interaction = MinimapManager.Instance.interaction;
            if (interaction == null)
            {
                return 0f;
            }

            return interaction.CurrentMapRotationZ;
        }

        private void ApplyRootAngle(float angle)
        {
            if (_rt == null)
            {
                Debug.LogError($"[MapMarker] 应用根节点旋转失败: 物体 {name} 的 _rt 为空，angle={angle}");
                return;
            }

            _rt.localEulerAngles = new Vector3(0f, 0f, angle);
        }

        private void ApplyRotatingAngle(float angle)
        {
            if (rotatingPart != null)
            {
                rotatingPart.localEulerAngles = new Vector3(0f, 0f, angle);
                return;
            }

            if (_rt == null)
            {
                Debug.LogError($"[MapMarker] 应用旋转失败: 物体 {name} 的 _rt 为空，angle={angle}");
                return;
            }

            _rt.localEulerAngles = new Vector3(0f, 0f, angle);
        }

        private void ResetRotationState()
        {
            if (_rt != null)
            {
                _rt.localEulerAngles = Vector3.zero;
            }

            if (rotatingPart != null)
            {
                rotatingPart.localEulerAngles = Vector3.zero;
            }
        }

        #endregion

        #region 显隐

        private void SetAlpha(float alpha)
        {
            if (_cg == null)
            {
                return;
            }

            _cg.alpha = alpha;
        }

        #endregion
    }
}