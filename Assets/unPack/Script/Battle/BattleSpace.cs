using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ATFramework.Battle
{
    /// <summary>静态寻路结果状态；只有 Complete 才可能通过后续路径与移动预算校验。</summary>
    public enum BattlePathStatus
    {
        /// <summary>空间端口报告已完整到达目标；路径结构仍需调用方验证。</summary>
        Complete,
        /// <summary>仅找到部分路径，不能直接作为可接纳移动。</summary>
        Partial,
        /// <summary>空间端口无法提供可用路径。</summary>
        Invalid
    }

    /// <summary>静态寻路端口的结果容器；复制路径点列表，调用方仍须校验首尾、有限值与整段可走性。</summary>
    public sealed class BattlePathResult
    {
        /// <summary>空间端口报告的完整性状态，不表示已通过角色移动校验。</summary>
        public BattlePathStatus Status
        {
            get;
        }
        /// <summary>按行进顺序保存的米制地面点只读副本。</summary>
        public IReadOnlyList<BattlePoint> Points
        {
            get;
        }
        /// <summary>空间端口附带的诊断，未提供时为空字符串。</summary>
        public string Diagnostic
        {
            get;
        }

        /// <summary>
        /// 复制路径点并保存端口状态；空点输入归一为空列表，不在构造时推断寻路成功。
        /// </summary>
        public BattlePathResult(BattlePathStatus status, IEnumerable<BattlePoint> points, string diagnostic = "")
        {
            Status = status;
            Points = new ReadOnlyCollection<BattlePoint>(new List<BattlePoint>(points ?? Array.Empty<BattlePoint>()));
            Diagnostic = diagnostic ?? "";
        }
    }

    /// <summary>静态地面、边界与墙体查询端口；角色动态占位只由战斗核心校验，不混入静态地图结果。</summary>
    public interface IBattleSpace
    {
        /// <summary>静态地图查询数据的版本；适配层在会影响查询结果的数据变化时更新，供预览和规划识别失效。</summary>
        long MapVersion
        {
            get;
        }

        /// <summary>
        /// 按米制角色半径查询起点到终点的静态路径；Complete 应包含精确起终点，动态角色占位另行判断。
        /// </summary>
        /// <param name="start">起始地面点，坐标单位米。</param>
        /// <param name="destination">目标地面点，坐标单位米。</param>
        /// <param name="actorRadius">角色占位半径，单位米，用于静态区域内缩与障碍避让。</param>
        BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius);

        /// <summary>
        /// 检查米制角色半径能否放入指定地面点的静态可走区域；不包含其他角色的动态占位。
        /// </summary>
        bool IsPointWalkable(BattlePoint point, double actorRadius);

        /// <summary>
        /// 按米制角色半径检查路径每一完整线段的边界内缩和静态障碍；不能仅检查路径点。
        /// </summary>
        bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double actorRadius);

        /// <summary>
        /// 检查两地面点之间的静态墙体视线；是否要求此查询由能力目标规则决定。
        /// </summary>
        bool HasLineOfSight(BattlePoint start, BattlePoint destination);
    }

    /// <summary>单调累计的活动规划毫秒时钟；应用暂停期间由调用方停止累计，规划器不拥有时钟生命周期。</summary>
    public interface IBattlePlanningClock
    {
        /// <summary>累计活动时间，单位毫秒，须有限且单调；暂停期间保持读数不变。</summary>
        double ElapsedMilliseconds
        {
            get;
        }
    }
}
