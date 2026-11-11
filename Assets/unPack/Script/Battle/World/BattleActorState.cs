using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 某一数据版本中的角色可变事实，由角色、状态及时间轴组件通过当前执行上下文访问。
    /// 跨事务只传 ActorId 或 ActorViewSnapshot；Fork 必须复制本对象及其可变子对象。
    /// </summary>
    internal sealed class BattleActorState
    {
        /// <summary>
        /// 本场冻结的角色定义；初始化时绑定，Fork 共享，角色状态写入不修改它。
        /// </summary>
        internal ActorDefinition Definition;
        /// <summary>
        /// 角色中心在战斗 XZ 平面的坐标，单位米；移动接纳时写入。
        /// </summary>
        internal BattlePoint Position;
        /// <summary>
        /// 角色在 XZ 平面的朝向；移动和瞄准输入更新，零距离转向保留旧值。
        /// </summary>
        internal BattlePoint Facing;
        /// <summary>
        /// 当前生命值；伤害和治疗组件写入，归零后在整批结果末尾执行死亡清理。
        /// </summary>
        internal int Hp;
        /// <summary>
        /// 当前技能资源；行动提交时扣除，吟唱被死亡取消也不返还已扣资源。
        /// </summary>
        internal int Ep;
        /// <summary>
        /// 防御是否生效；效果可修改，角色下次开放决策或死亡时解除。
        /// </summary>
        internal bool Defending;
        /// <summary>
        /// 就绪排程的代数；重新排程和死亡时递增，使旧 ActorReady 条目无需删除即可失效。
        /// </summary>
        internal long ReadyGeneration;
        /// <summary>
        /// 下一次预计就绪的绝对 AT；开放决策或死亡时清空，须与条目的 AT 和代数同时匹配。
        /// </summary>
        internal long? ReadyAt;
        /// <summary>
        /// 当前待落地的吟唱；行动开始时建立，完成或死亡取消时清空，Fork 独立复制。
        /// </summary>
        internal BattlePendingCast Cast;
        /// <summary>
        /// 当前状态实例列表；状态组件增删和推进，死亡时移除全部实例，Fork 深复制每个元素。
        /// </summary>
        internal readonly List<BattleStatusState> Statuses = new List<BattleStatusState>();
        /// <summary>仅本 World 数据版本拥有的贡献、Buff 和反应状态，Fork 时深复制。</summary>
        internal BattleActorFeatureState Features = new BattleActorFeatureState();
        /// <summary>按贡献修订失效的属性缓存，不与候选副本共享可变数据。</summary>
        internal BattleAttributeEvaluator AttributeEvaluator = new BattleAttributeEvaluator();
        /// <summary>
        /// 最近一次完整只读视图；查询须逐项核对当前事实后才可复用。
        /// Fork 可共享不可变视图，任一候选的后续变化仅替换自己的缓存引用。
        /// </summary>
        internal ActorViewSnapshot CachedView;
        /// <summary>
        /// 生命是否仍大于零；时间轴有效性和结果应用据此跳过已死亡角色。
        /// </summary>
        internal bool Alive => Hp > 0;

        /// <summary>
        /// 复制当前角色和可变子对象，保留冻结定义引用及所有数值事实。
        /// 返回对象尚未加入索引；调用方须让 Actors 与 ActorsById 指向同一份复制角色。
        /// </summary>
        internal BattleActorState Copy()
        {
            var copy = new BattleActorState
            {
                Definition = Definition,
                Position = Position,
                Facing = Facing,
                Hp = Hp,
                Ep = Ep,
                Defending = Defending,
                ReadyGeneration = ReadyGeneration,
                ReadyAt = ReadyAt,
                Cast = Cast?.Copy(),
                Features = Features.Copy(),
                AttributeEvaluator = AttributeEvaluator,
                CachedView = CachedView
            };
            foreach (var status in Statuses)
            {
                copy.Statuses.Add(status.Copy());
            }

            return copy;
        }
    }
}
