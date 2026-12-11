using GamePlayArchitecture;
using UnityEngine;

namespace LifeSurvivor
{
    public enum PlayerSkillAction
    {
        Dodge,
        ThrowGrenade
    }

    /// <summary>按下时固定输入、会话和命令票据；排队期间不重新读取鼠标或替换成新局状态。</summary>
    public sealed class PlayerSkillCommand : AbstractEventArgs
    {
        public PlayerSkills Target
        {
            get;
        }

        public PlayerSkillRuntime Run
        {
            get;
        }

        public UICommandTicket Ticket
        {
            get;
        }

        public PlayerSkillAction Action
        {
            get;
        }

        public Vector2 PointOrDirection
        {
            get;
        }

        public PlayerSkillCommand(PlayerSkills target, PlayerSkillRuntime run, UICommandTicket ticket,
            PlayerSkillAction action, Vector2 input)
        {
            Target = target;
            Run = run;
            Ticket = ticket;
            Action = action;
            PointOrDirection = input;
            Priority = Priority.Logic;
        }
    }

    /// <summary>显示只重读 Source.Runtime；Run 用于拒绝旧局通知，数量与冷却没有 UI 副本。</summary>
    public sealed class PlayerSkillsChanged : AbstractEventArgs
    {
        public PlayerSkills Source
        {
            get;
        }

        public PlayerSkillRuntime Run
        {
            get;
        }

        public PlayerSkillsChanged(PlayerSkills source)
        {
            Source = source;
            Run = source.Runtime;
            Priority = Priority.Appearance;
        }
    }
}
