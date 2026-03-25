using UnityEngine;

namespace GridMovement.Modules.SquadSystem
{
    /// <summary>
    /// 可挂载的基于射线的碰撞检测策略（Inspector 配置）。
    /// 会自动从父层的 SquadController 读取坐标平面。
    /// </summary>
    public class RaycastCollisionStrategyComponent : MonoBehaviour, ICollisionStrategy
    {
        [SerializeField] private LayerMask obstacleLayer;
        [SerializeField, Range(0.1f, 2f)] private float rayLengthMultiplier = 0.9f;

        private RaycastHit lastHit;
        private SquadController cachedController;

        private void Awake()
        {
            cachedController = GetComponentInParent<SquadController>();
            if (cachedController == null)
            {
                Debug.LogWarning("RaycastCollisionStrategyComponent 未找到父级 SquadController，将默认使用 XY 平面。");
            }
        }

        public bool CanMove(Vector3 currentPosition, Vector2Int direction, float gridSize)
        {
            CoordinatePlane plane = cachedController != null ? cachedController.Plane : CoordinatePlane.XY;
            Vector3 direction3D = ConvertDirection(direction, plane);
            float rayLength = gridSize * rayLengthMultiplier;

            bool hasHit = Physics.Raycast(
                currentPosition,
                direction3D,
                out lastHit,
                rayLength,
                obstacleLayer
            );

            Debug.DrawRay(currentPosition, direction3D * rayLength, hasHit ? Color.red : Color.green, 0.3f);
            return !hasHit;
        }

        public Collider GetLastHitCollider()
        {
            return lastHit.collider;
        }

        private static Vector3 ConvertDirection(Vector2Int direction, CoordinatePlane plane)
        {
            switch (plane)
            {
                case CoordinatePlane.XY:
                    return new Vector3(direction.x, direction.y, 0);
                case CoordinatePlane.XZ:
                    return new Vector3(direction.x, 0, direction.y);
                case CoordinatePlane.YZ:
                    return new Vector3(0, direction.y, direction.x);
                default:
                    return Vector3.zero;
            }
        }
    }
}


