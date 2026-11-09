using System.Collections.Generic;
using ATFramework.Battle;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>
    /// 标识一张玩家决策内的输入解释方式，由回合交互器负责切换。
    /// 自由态移动角色显示，地面瞄准只移动圆心，提交态阻止重复终结输入。
    /// </summary>
    public enum BattleDemoInteractionState
    {
        FreePosition,
        MagicList,
        GroundAim,
        ActorAim,
        Submitting
    }

    /// <summary>
    /// 保存单张决策令牌内的试走显示数据，供交互器、可达区和 HUD 读取。
    /// TurnOrigin 固定为该决策的核心起点，Position 仅是试走显示位置；费用按起点到终点的路径重算。
    /// 会话、令牌、状态修订、角色或地图版本变化即失效，草稿自身不写核心事实。
    /// </summary>
    public sealed class BattleDemoTurnDraft
    {
        /// <summary>
        /// 创建草稿时的战斗实例编号；Retry 等新实例不能继承旧草稿。
        /// </summary>
        public long SessionId
        {
            get;
        }

        /// <summary>
        /// 创建草稿时的行动决策令牌；行动权变化后即使角色相同也不可复用。
        /// </summary>
        public long DecisionToken
        {
            get;
        }

        /// <summary>
        /// 创建时核心状态修订；提交接纳或其他事实改变后用于阻止旧显示回拉。
        /// </summary>
        public long StateRevision
        {
            get;
        }

        /// <summary>
        /// 创建时空间端口的地图版本；导航规则变化后路径与可达区须重建。
        /// </summary>
        public long MapVersion
        {
            get;
        }

        /// <summary>
        /// 本次决策拥有者的稳定编号，草稿只控制该角色的表现位置。
        /// </summary>
        public int ActorId
        {
            get;
        }

        /// <summary>
        /// 本次回合固定的核心 X/Z 起点，单位为米；整个草稿生命周期内不随试走变化。
        /// </summary>
        public BattlePoint TurnOrigin
        {
            get;
        }

        /// <summary>
        /// 交互器更新的试走显示终点，单位为米；提交前不会写入核心坐标。
        /// </summary>
        public BattlePoint Position
        {
            get; internal set;
        }

        /// <summary>
        /// 试走表现沿观察相机横向移动时更新的朝向，不表示核心已结算朝向。
        /// </summary>
        public bool FacingLeft
        {
            get; internal set;
        }

        /// <summary>
        /// 最近一次与其他存活单位半径比较的占位结果；试走可保留，终结提交会同步重验。
        /// </summary>
        public bool PositionOccupied
        {
            get; internal set;
        }

        /// <summary>
        /// 从固定 TurnOrigin 到当前 Position 的有效导航路径总米数，用于预算与预计移动 AT。
        /// </summary>
        public double PathLength
        {
            get; internal set;
        }

        /// <summary>
        /// 空间端口最近返回的起点到试走终点路径，供辅助线绘制与长度计算。
        /// </summary>
        public IReadOnlyList<BattlePoint> Path
        {
            get; internal set;
        }

        /// <summary>
        /// 此草稿已接收的预演更新次数；仅供表现缓存辨别更新，不是核心 StateRevision。
        /// </summary>
        public long PreviewRevision
        {
            get; internal set;
        }

        /// <summary>
        /// 由交互器在有效玩家决策下创建，要求快照含决策令牌、决策角色及其存活视图。
        /// 捕获四类版本与固定起点，显示位置从起点开始，初始路径仅含起点。
        /// </summary>
        internal BattleDemoTurnDraft(long sessionId, BattleViewSnapshot snapshot, long mapVersion)
        {
            SessionId = sessionId;
            DecisionToken = snapshot.DecisionToken.Value;
            StateRevision = snapshot.StateRevision;
            MapVersion = mapVersion;
            ActorId = snapshot.DecisionActorId.Value;
            Position = TurnOrigin = snapshot.GetActor(ActorId).Position;
            FacingLeft = snapshot.GetActor(ActorId).Facing.X < 0;
            Path = new[]
            {
                TurnOrigin
            };
        }

        /// <summary>
        /// 比较当前会话、令牌、核心修订、地图版本及决策角色，要求同一角色仍存活。
        /// 快照为空或任一身份不匹配即返回假；调用方据此放弃旧预演和显示所有权。
        /// </summary>
        public bool Matches(long sessionId, BattleViewSnapshot snapshot, long mapVersion)
        {
            return snapshot
                != null
                && SessionId
                == sessionId
                && DecisionToken
                == snapshot.DecisionToken
                && StateRevision
                == snapshot.StateRevision
                && ActorId
                == snapshot.DecisionActorId
                && MapVersion
                == mapVersion
                && snapshot.GetActor(
                ActorId
            ).IsAlive;
        }
    }
}
