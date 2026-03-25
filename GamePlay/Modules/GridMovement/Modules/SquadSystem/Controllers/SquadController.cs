using System;
using System.Collections.Generic;
using UnityEngine;

namespace GridMovement.Modules.SquadSystem
{
    /// <summary>
    /// 队伍控制器 - 统一管理坐标系
    /// </summary>
    public class SquadController : MonoBehaviour
    {
        [Header("坐标系配置")]
        [SerializeField] private CoordinatePlane coordinatePlane = CoordinatePlane.XY;
        [SerializeField] private bool autoApplyOnStart = true;

        [Header("队伍配置")]
        [SerializeField] private GridMover leader;
        [SerializeField] private List<GridMover> members = new List<GridMover>();

        [Header("输入配置")]
        [SerializeField] private float moveInterval = 0.15f;
        [SerializeField] private float firstMoveDelay = 0.1f;
        [SerializeField] private MonoBehaviour inputStrategyBehaviour; // 挂载任意实现了 IInputStrategy 的组件

        private IInputStrategy inputStrategy;

        [Header("碰撞配置")]
        [SerializeField] private MonoBehaviour collisionStrategyBehaviour; // 挂载任意实现了 ICollisionStrategy 的组件
        private ICollisionStrategy collisionStrategy;

        // 队伍事件
        public event Action<GridMover, GridMover> OnLeaderChanged;
        public event Action<GridMover> OnLeaderDied;
        public event Action OnSquadDisbanded;
        public event Action<GridMover, int> OnMemberAdded;
        public event Action<GridMover, int> OnMemberRemoved;
        public event Action OnFormationChanged;
        public event Action<CoordinatePlane> OnCoordinatePlaneChanged;

        // 属性
        public GridMover Leader => leader;
        public IReadOnlyList<GridMover> Members => members.AsReadOnly();
        public int TotalCount => (leader != null ? 1 : 0) + members.Count;
        public CoordinatePlane Plane => coordinatePlane;

        // 连续移动控制
        private Vector2Int currentInput = Vector2Int.zero;
        private float moveTimer = 0f;
        private bool isFirstMove = true;

        private void Start()
        {
            if (autoApplyOnStart)
            {
                ApplyCoordinatePlaneToAll();
            }

            if (leader != null)
            {
                SubscribeLeaderEvents();
            }

            // 读取输入策略
            inputStrategy = inputStrategyBehaviour as IInputStrategy;
            if (inputStrategy == null && inputStrategyBehaviour != null)
            {
                Debug.LogWarning($"指定的输入组件未实现 IInputStrategy：{inputStrategyBehaviour.GetType().Name}");
            }

            // 读取碰撞策略
            collisionStrategy = collisionStrategyBehaviour as ICollisionStrategy;
            if (collisionStrategy == null && collisionStrategyBehaviour != null)
            {
                Debug.LogWarning($"指定的碰撞组件未实现 ICollisionStrategy：{collisionStrategyBehaviour.GetType().Name}");
            }

            ApplyCollisionStrategyToAll();
        }

        private void OnDestroy()
        {
            UnsubscribeLeaderEvents();
        }

        #region 坐标系管理

        /// <summary>
        /// 设置坐标平面（运行时）
        /// </summary>
        public void SetCoordinatePlane(CoordinatePlane plane)
        {
            if (coordinatePlane == plane) return;

            coordinatePlane = plane;
            ApplyCoordinatePlaneToAll();
            OnCoordinatePlaneChanged?.Invoke(plane);
            Debug.Log($"🌍 坐标系已切换为: {plane}");
        }

        /// <summary>
        /// 应用坐标平面到所有成员
        /// </summary>
        public void ApplyCoordinatePlaneToAll()
        {
            if (leader != null)
            {
                leader.SetCoordinatePlane(coordinatePlane);
            }

            foreach (var member in members)
            {
                if (member != null)
                {
                    member.SetCoordinatePlane(coordinatePlane);
                }
            }

            Debug.Log($"✅ 已将坐标系 {coordinatePlane} 应用到 {TotalCount} 个单位");
        }

        /// <summary>
        /// 应用碰撞策略到所有成员
        /// </summary>
        public void ApplyCollisionStrategyToAll()
        {
            if (leader != null)
            {
                leader.CollisionStrategy = collisionStrategy;
            }
            foreach (var member in members)
            {
                if (member != null)
                {
                    member.CollisionStrategy = collisionStrategy;
                }
            }
        }

        #endregion

        #region 队长管理

        public void SetLeader(GridMover newLeader)
        {
            if (newLeader == null)
            {
                Debug.LogWarning("尝试设置空队长");
                return;
            }

            var oldLeader = leader;

            UnsubscribeLeaderEvents();
            members.Remove(newLeader);

            leader = newLeader;
            leader.SetCoordinatePlane(coordinatePlane); // 确保新队长使用正确的坐标系
            leader.CollisionStrategy = collisionStrategy; // 应用碰撞策略
            SubscribeLeaderEvents();

            OnLeaderChanged?.Invoke(oldLeader, newLeader);
        }

        private void SubscribeLeaderEvents()
        {
            if (leader == null) return;

            leader.OnStepBegin += OnLeaderStepBegin;
            leader.OnDeath += OnLeaderDeathHandler;
        }

        private void UnsubscribeLeaderEvents()
        {
            if (leader == null) return;

            leader.OnStepBegin -= OnLeaderStepBegin;
            leader.OnDeath -= OnLeaderDeathHandler;
        }

        private void OnLeaderDeathHandler()
        {
            var deadLeader = leader;
            OnLeaderDied?.Invoke(deadLeader);

            if (members.Count > 0)
            {
                var newLeader = members[0];
                members.RemoveAt(0);
                SetLeader(newLeader);
                Debug.Log($"💀 {deadLeader.name} 阵亡！{newLeader.name} 接任队长！");
            }
            else
            {
                leader = null;
                OnSquadDisbanded?.Invoke();
                Debug.Log("💀 队伍全灭，解散！");
            }
        }

        #endregion

        #region 队员管理

        public void AddMember(GridMover member)
        {
            if (member == null || member == leader || members.Contains(member))
            {
                Debug.LogWarning("无法添加队员：空引用、已是队长或已在队伍中");
                return;
            }

            member.SetCoordinatePlane(coordinatePlane); // 确保新队员使用正确的坐标系
            member.CollisionStrategy = collisionStrategy; // 应用碰撞策略
            members.Add(member);
            OnMemberAdded?.Invoke(member, members.Count - 1);
        }

        public bool RemoveMember(GridMover member)
        {
            int index = members.IndexOf(member);
            if (index >= 0)
            {
                members.RemoveAt(index);
                OnMemberRemoved?.Invoke(member, index);
                return true;
            }

            return false;
        }

        public void SwapMembers(int indexA, int indexB)
        {
            if (indexA < 0 || indexA >= members.Count || indexB < 0 || indexB >= members.Count)
            {
                Debug.LogWarning($"交换失败：索引越界 ({indexA}, {indexB})");
                return;
            }

            var temp = members[indexA];
            members[indexA] = members[indexB];
            members[indexB] = temp;

            OnFormationChanged?.Invoke();
        }

        public void PromoteMember(int index)
        {
            if (index < 0 || index >= members.Count)
            {
                Debug.LogWarning($"提升失败：索引越界 ({index})");
                return;
            }

            var newLeader = members[index];
            members.RemoveAt(index);

            if (leader != null)
            {
                members.Insert(0, leader);
            }

            SetLeader(newLeader);
            OnFormationChanged?.Invoke();
        }

        public void InsertMember(GridMover member, int index)
        {
            if (member == null || member == leader || members.Contains(member))
            {
                Debug.LogWarning("无法插入队员：空引用、已是队长或已在队伍中");
                return;
            }

            member.SetCoordinatePlane(coordinatePlane); // 确保新队员使用正确的坐标系
            member.CollisionStrategy = collisionStrategy; // 应用碰撞策略
            index = Mathf.Clamp(index, 0, members.Count);
            members.Insert(index, member);
            OnMemberAdded?.Invoke(member, index);
        }

        public void ClearMembers()
        {
            members.Clear();
            OnFormationChanged?.Invoke();
        }

        public int GetMemberIndex(GridMover member)
        {
            return members.IndexOf(member);
        }

        #endregion

        #region 移动逻辑

        private void OnLeaderStepBegin(Vector2Int direction, Vector3Int targetGrid)
        {
            if (leader == null) return;

            List<Vector3Int> previousPositions = new List<Vector3Int> { leader.CurrentGridPosition };
            foreach (var member in members)
            {
                previousPositions.Add(member.CurrentGridPosition);
            }

            for (int i = 0; i < members.Count; i++)
            {
                Vector3Int followTarget = previousPositions[i];
                Vector3Int currentPos = members[i].CurrentGridPosition;

                // 根据坐标平面计算步进
                Vector2Int step = CalculateStep(currentPos, followTarget);
                if (step != Vector2Int.zero)
                {
                    members[i].AddMoveStep(step);
                }
            }
        }

        /// <summary>
        /// 根据坐标平面计算步进
        /// </summary>
        private Vector2Int CalculateStep(Vector3Int from, Vector3Int to)
        {
            switch (coordinatePlane)
            {
                case CoordinatePlane.XY:
                    return new Vector2Int(to.x - from.x, to.y - from.y);
                case CoordinatePlane.XZ:
                    return new Vector2Int(to.x - from.x, to.z - from.z);
                case CoordinatePlane.YZ:
                    return new Vector2Int(to.z - from.z, to.y - from.y);
                default:
                    return Vector2Int.zero;
            }
        }

        #endregion

        #region 输入处理（支持长按，松开立即停止）

        private void Update()
        {
            if (leader == null) return;
            ProcessContinuousInput();
        }

        /// <summary>
        /// 处理连续输入（支持长按，松开立即停止）
        /// </summary>
        private void ProcessContinuousInput()
        {
            Vector2Int newInput = GetInputDirection();

            // 检测输入变化
            if (newInput != currentInput)
            {
                // 松开按键 - 立即清空队列
                if (newInput == Vector2Int.zero)
                {
                    leader.ClearMoveQueue();
                    foreach (var member in members)
                    {
                        member.ClearMoveQueue();
                    }
                }

                currentInput = newInput;
                moveTimer = 0f;
                isFirstMove = true;

                // 立即执行第一次移动
                if (currentInput != Vector2Int.zero)
                {
                    ExecuteMove();
                }
            }
            // 持续按住同一方向
            else if (currentInput != Vector2Int.zero)
            {
                moveTimer += Time.deltaTime;
                float currentDelay = isFirstMove ? firstMoveDelay : moveInterval;

                if (moveTimer >= currentDelay)
                {
                    moveTimer = 0f;
                    isFirstMove = false;
                    ExecuteMove();
                }
            }
        }

        /// <summary>
        /// 获取当前输入方向
        /// </summary>
        private Vector2Int GetInputDirection()
        {
            if (inputStrategy != null)
            {
                return inputStrategy.ReadDirection();
            }

            // 回退到键盘（未配置策略时）
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) return new Vector2Int(0, 1);
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) return new Vector2Int(0, -1);
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) return new Vector2Int(-1, 0);
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) return new Vector2Int(1, 0);
            return Vector2Int.zero;
        }

        /// <summary>
        /// 执行移动
        /// </summary>
        private void ExecuteMove()
        {
            if (leader != null && currentInput != Vector2Int.zero)
            {
                leader.AddMoveStep(currentInput);
            }
        }

        #endregion

        #region 调试辅助

        private void OnDrawGizmos()
        {
            if (leader == null) return;

            Gizmos.color = Color.green;
            Vector3 previousPos = leader.transform.position;

            foreach (var member in members)
            {
                if (member != null)
                {
                    Gizmos.DrawLine(previousPos, member.transform.position);
                    previousPos = member.transform.position;
                }
            }
        }

        // 在 Inspector 中显示坐标系信息
        private void OnValidate()
        {
            if (Application.isPlaying && autoApplyOnStart)
            {
                ApplyCoordinatePlaneToAll();
            }
        }

        #endregion
    }
}


