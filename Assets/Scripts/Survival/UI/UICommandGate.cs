using System;

namespace LifeSurvivor
{
    /// <summary>命令保留点击时显示的会话、阶段和界面版本，不在延迟派发时换成新凭据。</summary>
    public readonly struct UICommandTicket
    {
        public readonly long Version;
        public readonly Guid Session;
        public readonly SurvivalPhase Phase;

        internal UICommandTicket(long version, Guid session, SurvivalPhase phase)
        {
            Version = version;
            Session = session;
            Phase = phase;
        }
    }

    public sealed class UICommandGate
    {
        private long _version;

        public void Invalidate()
        {
            ++_version;
        }

        public UICommandTicket Issue(Guid session, SurvivalPhase phase) => new UICommandTicket(_version, session, phase);

        public bool TryAccept(UICommandTicket ticket, Guid session, SurvivalPhase phase)
        {
            if (ticket.Version != _version || ticket.Session != session || ticket.Phase != phase)
            {
                return false;
            }
            // 同一显示上下文只接纳一个操作，重复点击或同帧多种输入不能连跳两层菜单。
            ++_version;
            return true;
        }
    }
}
