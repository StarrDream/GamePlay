using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace GridMovement.Modules.SquadSystem
{
    /// <summary>
    /// 网格移动器 - 坐标系由外部控制
    /// </summary>
    public class GridMover : MonoBehaviour
    {
        [Header("移动配置")] [SerializeField] private float gridSize = 1f;
        [SerializeField] private float moveSpeed = 5f;

        // 碰撞检测策略（外部注入）
        public ICollisionStrategy CollisionStrategy { get; set; }

        // 坐标系（由 SquadController 设置）
        private CoordinatePlane coordinatePlane = CoordinatePlane.XY;

        // 状态属性
        public Vector3Int CurrentGridPosition { get; private set; }
        public Vector2Int CurrentDirection { get; private set; } = Vector2Int.down;
        public bool IsMoving => moveCoroutine != null;
        public float MoveProgress { get; private set; }
        public CoordinatePlane Plane => coordinatePlane;
        public float GridSize => gridSize;

        // 事件系统
        public event Action<Vector2Int, Vector3Int> OnStepBegin;
        public event Action<Vector2Int, Vector3Int> OnStepMoved;
        public event Action<Vector2Int, Collider> OnMoveFailed;
        public event Action<Vector2Int, Vector2Int> OnDirectionChanged;
        public event Action OnMoveComplete;
        public event Action OnDeath;

        private readonly Queue<Vector2Int> moveQueue = new Queue<Vector2Int>();
        private Coroutine moveCoroutine;

        private void Awake()
        {
            CurrentGridPosition = WorldToGrid(transform.position);
        }

        /// <summary>
        /// 设置坐标平面（由 SquadController 调用）
        /// </summary>
        public void SetCoordinatePlane(CoordinatePlane plane)
        {
            coordinatePlane = plane;
            CurrentGridPosition = WorldToGrid(transform.position);
        }

        /// <summary>
        /// 添加移动步骤到队列
        /// </summary>
        public void AddMoveStep(Vector2Int step)
        {
            moveQueue.Enqueue(step);
            if (!IsMoving)
            {
                moveCoroutine = StartCoroutine(ProcessMoveQueue());
            }
        }

        /// <summary>
        /// 清空移动队列（立即停止）
        /// </summary>
        public void ClearMoveQueue()
        {
            moveQueue.Clear();
        }

        /// <summary>
        /// 强制停止所有移动（包括当前正在执行的）
        /// </summary>
        public void ForceStop()
        {
            moveQueue.Clear();
            if (moveCoroutine != null)
            {
                StopCoroutine(moveCoroutine);
                moveCoroutine = null;
            }
        }

        /// <summary>
        /// 触发死亡（供外部调用）
        /// </summary>
        public void Die()
        {
            OnDeath?.Invoke();
        }

        private IEnumerator ProcessMoveQueue()
        {
            while (moveQueue.Count > 0)
            {
                var step = moveQueue.Dequeue();

                // 碰撞检测
                if (CollisionStrategy != null)
                {
                    bool canMove = CollisionStrategy.CanMove(transform.position, step, gridSize);
                    if (!canMove)
                    {
                        OnMoveFailed?.Invoke(step, CollisionStrategy.GetLastHitCollider());
                        continue;
                    }
                }

                // 计算目标位置（根据坐标平面转换）
                var targetGrid = CurrentGridPosition + Vector2IntToVector3Int(step);
                Vector3 targetWorld = GridToWorld(targetGrid);

                // 更新方向
                UpdateDirection(step);

                // 触发移动开始事件
                OnStepBegin?.Invoke(step, targetGrid);

                // 执行移动
                yield return StartCoroutine(SmoothMove(targetWorld));

                // 更新网格位置
                CurrentGridPosition = targetGrid;

                // 触发移动完成事件
                OnStepMoved?.Invoke(step, CurrentGridPosition);
            }

            moveCoroutine = null;
            OnMoveComplete?.Invoke();
        }

        private IEnumerator SmoothMove(Vector3 targetPosition)
        {
            Vector3 startPosition = transform.position;
            float distance = Vector3.Distance(startPosition, targetPosition);
            float duration = distance / moveSpeed;
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                MoveProgress = Mathf.Clamp01(elapsed / duration);
                transform.position = Vector3.Lerp(startPosition, targetPosition, MoveProgress);
                yield return null;
            }

            transform.position = targetPosition;
            MoveProgress = 0f;
        }

        private void UpdateDirection(Vector2Int newDirection)
        {
            if (newDirection != Vector2Int.zero && newDirection != CurrentDirection)
            {
                var oldDirection = CurrentDirection;
                CurrentDirection = newDirection;
                OnDirectionChanged?.Invoke(oldDirection, CurrentDirection);
            }
        }

        #region 坐标转换工具

        /// <summary>
        /// Vector2Int 转换为 Vector3Int（根据坐标平面）
        /// </summary>
        private Vector3Int Vector2IntToVector3Int(Vector2Int v2)
        {
            switch (coordinatePlane)
            {
                case CoordinatePlane.XY:
                    return new Vector3Int(v2.x, v2.y, 0);
                case CoordinatePlane.XZ:
                    return new Vector3Int(v2.x, 0, v2.y);
                case CoordinatePlane.YZ:
                    return new Vector3Int(0, v2.y, v2.x);
                default:
                    return new Vector3Int(v2.x, v2.y, 0);
            }
        }

        /// <summary>
        /// 世界坐标转网格坐标
        /// </summary>
        private Vector3Int WorldToGrid(Vector3 worldPos)
        {
            switch (coordinatePlane)
            {
                case CoordinatePlane.XY:
                    return new Vector3Int(
                        Mathf.RoundToInt(worldPos.x / gridSize),
                        Mathf.RoundToInt(worldPos.y / gridSize),
                        0
                    );
                case CoordinatePlane.XZ:
                    return new Vector3Int(
                        Mathf.RoundToInt(worldPos.x / gridSize),
                        0,
                        Mathf.RoundToInt(worldPos.z / gridSize)
                    );
                case CoordinatePlane.YZ:
                    return new Vector3Int(
                        0,
                        Mathf.RoundToInt(worldPos.y / gridSize),
                        Mathf.RoundToInt(worldPos.z / gridSize)
                    );
                default:
                    return Vector3Int.zero;
            }
        }

        /// <summary>
        /// 网格坐标转世界坐标
        /// </summary>
        private Vector3 GridToWorld(Vector3Int gridPos)
        {
            switch (coordinatePlane)
            {
                case CoordinatePlane.XY:
                    return new Vector3(
                        gridPos.x * gridSize,
                        gridPos.y * gridSize,
                        transform.position.z // 保持原始 Z 坐标
                    );
                case CoordinatePlane.XZ:
                    return new Vector3(
                        gridPos.x * gridSize,
                        transform.position.y, // 保持原始 Y 坐标
                        gridPos.z * gridSize
                    );
                case CoordinatePlane.YZ:
                    return new Vector3(
                        transform.position.x, // 保持原始 X 坐标
                        gridPos.y * gridSize,
                        gridPos.z * gridSize
                    );
                default:
                    return Vector3.zero;
            }
        }

        /// <summary>
        /// 获取方向的 3D 向量（用于 Gizmos）
        /// </summary>
        private Vector3 GetDirection3D(Vector2Int direction)
        {
            switch (coordinatePlane)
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

        #endregion

        #region 调试可视化

        private void OnDrawGizmosSelected()
        {
            if (Application.isPlaying)
            {
                // 绘制当前网格
                Gizmos.color = Color.cyan;
                Vector3 gridCenter = GridToWorld(CurrentGridPosition);

                // 根据坐标平面绘制不同的立方体
                Vector3 cubeSize = Vector3.one * gridSize * 0.9f;
                switch (coordinatePlane)
                {
                    case CoordinatePlane.XY:
                        cubeSize.z = 0.1f;
                        break;
                    case CoordinatePlane.XZ:
                        cubeSize.y = 0.1f;
                        break;
                    case CoordinatePlane.YZ:
                        cubeSize.x = 0.1f;
                        break;
                }

                Gizmos.DrawWireCube(gridCenter, cubeSize);

                // 绘制方向箭头
                Gizmos.color = Color.yellow;
                Vector3 directionArrow = GetDirection3D(CurrentDirection) * gridSize * 0.5f;
                Gizmos.DrawRay(gridCenter, directionArrow);
            }
        }

        #endregion
    }
}