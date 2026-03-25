using UnityEngine;

namespace GridMovement.Modules.SquadSystem
{
    /// <summary>
    /// 示例：如何使用完整的队伍系统
    /// </summary>
    public class SquadExample : MonoBehaviour
    {
        [SerializeField] private SquadController squad;
        [SerializeField] private LayerMask obstacleLayer;

        private void Start()
        {
            // 订阅事件（碰撞与输入策略均改为由 SquadController 在 Inspector 配置并统一分发）
            SubscribeEvents();
        }

        private void SubscribeEvents()
        {
            if (squad.Leader == null) return;

            // 队长事件
            squad.Leader.OnDirectionChanged += (oldDir, newDir) =>
            {
                Debug.Log($"🧭 队长转向：{oldDir} → {newDir}");
                // 这里可以更新动画状态机
                // animator.SetInteger("DirX", newDir.x);
                // animator.SetInteger("DirY", newDir.y);
            };

            squad.Leader.OnMoveFailed += (direction, collider) =>
            {
                Debug.Log($"🚫 移动失败！方向：{direction}，碰到：{collider?.name}");
            };

            // 队伍事件
            squad.OnLeaderChanged += (oldLeader, newLeader) =>
            {
                Debug.Log($"👑 队长更替：{oldLeader?.name} → {newLeader.name}");
                // 为新队长订阅事件
                SubscribeLeaderEvents(newLeader);
            };

            squad.OnLeaderDied += (deadLeader) =>
            {
                Debug.Log($"💀 队长 {deadLeader.name} 阵亡！");
            };

            squad.OnSquadDisbanded += () =>
            {
                Debug.Log("☠️ 队伍全灭！");
                // 这里可以显示游戏结束界面
            };

            squad.OnMemberAdded += (member, index) =>
            {
                Debug.Log($"➕ 队员加入：{member.name} (索引 {index})");
            };

            squad.OnMemberRemoved += (member, index) =>
            {
                Debug.Log($"➖ 队员离开：{member.name} (原索引 {index})");
            };
        }

        /// <summary>
        /// 为新队长订阅事件（队长更替时调用）
        /// </summary>
        private void SubscribeLeaderEvents(GridMover newLeader)
        {
            newLeader.OnDirectionChanged += (oldDir, newDir) =>
            {
                Debug.Log($"🧭 新队长转向：{oldDir} → {newDir}");
            };

            newLeader.OnMoveFailed += (direction, collider) =>
            {
                Debug.Log($"🚫 新队长移动失败！方向：{direction}");
            };
        }

        // 测试功能的快捷键
        private void Update()
        {
            // K键：队长死亡
            if (Input.GetKeyDown(KeyCode.K))
            {
                squad.Leader?.Die();
            }

            // 1键：交换前两个队员
            if (Input.GetKeyDown(KeyCode.Alpha1) && squad.Members.Count >= 2)
            {
                squad.SwapMembers(0, 1);
                Debug.Log("🔄 已交换前两个队员位置");
            }

            // 2键：提升第一个队员为队长
            if (Input.GetKeyDown(KeyCode.Alpha2) && squad.Members.Count > 0)
            {
                squad.PromoteMember(0);
                Debug.Log("⬆️ 第一个队员已提升为队长");
            }

            // 3键：移除最后一个队员
            if (Input.GetKeyDown(KeyCode.Alpha3) && squad.Members.Count > 0)
            {
                var lastMember = squad.Members[squad.Members.Count - 1];
                squad.RemoveMember(lastMember);
                Debug.Log($"➖ 已移除队员：{lastMember.name}");
            }
        }
    }
}


