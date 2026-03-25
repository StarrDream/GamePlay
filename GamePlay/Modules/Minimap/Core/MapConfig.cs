using UnityEngine;

namespace Minimap.Core
{
    /// <summary>
    /// 小地图模式枚举
    /// </summary>
    public enum MinimapMode
    {
        /// <summary>
        /// 模式1：玩家居中 + 固定指北 (MOBA/RPG)
        /// 地图平移，不旋转；玩家图标旋转。
        /// </summary>
        PlayerCenter_FixedNorth,

        /// <summary>
        /// 模式2：玩家居中 + 地图旋转 (赛车/FPS/动作)
        /// 地图平移且反向旋转；玩家图标固定朝上。
        /// </summary>
        PlayerCenter_RotateMap,

        /// <summary>
        /// 模式3：自由视角 + 固定指北 (RTS/大地图)
        /// 地图固定不动，支持自由拖拽；玩家图标在地图上移动并旋转。
        /// </summary>
        FreeCamera_FixedNorth
    }

    [CreateAssetMenu(fileName = "MapConfig", menuName = "StellarFramework/Minimap/Map Config")]
    public class MapConfig : ScriptableObject
    {
        public enum MapShape
        {
            Rectangle,
            Circle
        }

        [Header("核心表现模式")] [Tooltip("决定小地图的旋转与居中逻辑")]
        public MinimapMode mode = MinimapMode.PlayerCenter_FixedNorth;

        public MapShape shape = MapShape.Rectangle;

        [Header("3D 世界边界")] public float minX = -500f;
        public float maxX = 500f;
        public float minZ = -500f;
        public float maxZ = 500f;

        [Header("2D UI 设置")] public Sprite mapSprite;

        [Tooltip("UI上的地图显示区域大小(像素)，请确保和图片实际分辨率比例一致")]
        public float mapUIWidth = 1024f;

        public float mapUIHeight = 1024f;

        [Header("坐标修正")] public bool flipHorizontal;
        public bool flipVertical;

        // 辅助属性
        public float RangeX => maxX - minX;
        public float RangeZ => maxZ - minZ;
    }
}