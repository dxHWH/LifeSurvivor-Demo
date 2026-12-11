using System;

namespace GamePlayArchitecture.Combat
{
    /// <summary>
    /// 一次出生的会话、属性回调与战斗实体引用。
    /// CombatantBehaviour 消费上下文并创建出生，后续表现和技能读取同一个结果。
    /// </summary>
    public class CombatActorContext : ActorComponentContext
    {
        public CombatantBehaviour Combat
        {
            get;
        }

        public ACombatSessionBehaviour Session
        {
            get;
        }

        public Combatant Birth
        {
            get;
            private set;
        }

        internal Action<Combatant> BeforeFill
        {
            get;
        }

        internal Action<CombatantBehaviour> AfterCreate
        {
            get;
        }

        private readonly CombatWorld _world;
        private bool _consumed;

        public CombatActorContext(CombatantBehaviour combat, ACombatSessionBehaviour session,
            Action<Combatant> beforeFill = null, Action<CombatantBehaviour> afterCreate = null)
        {
            if (combat == null || session == null || session.Runtime == null || session.Runtime.Ended)
            {
                throw new ArgumentException("角色上下文需要战斗组件与已启动的会话。");
            }

            Combat = combat;
            Session = session;
            _world = session.Runtime;
            BeforeFill = beforeFill;
            AfterCreate = afterCreate;
        }

        internal static CombatActorContext Begin(ActorComponentContext context, CombatantBehaviour combat)
        {
            var run = context as CombatActorContext;
            if (run == null || run.Combat != combat || run._consumed || run.Session == null ||
                run.Session.Runtime != run._world || run._world.Ended)
            {
                throw new InvalidOperationException("出生上下文不匹配、已使用或会话已失效。");
            }

            run._consumed = true;
            return run;
        }

        internal void RecordBirth(Combatant birth) => Birth = birth;

        /// <summary>后续组件只取得本 Actor、本会话、本次出生；池配置阶段也使用同一检查。</summary>
        internal static CombatActorContext Require(ActorComponentContext context, AActor owner)
        {
            var run = context as CombatActorContext;
            if (run == null || run.Combat == null || run.Combat.Owner != owner || run.Session == null ||
                run.Session.Runtime != run._world || run.Birth == null || run.Combat.Runtime != run.Birth || !run.Birth.IsAlive)
            {
                throw new InvalidOperationException("角色组件需要所属 Actor 当前有效出生，不能沿用旧局或旧租用。");
            }

            return run;
        }
    }
}
