using System;

namespace GamePlayArchitecture.Combat
{
    public enum BuffChangeKind
    {
        Added,
        Refreshed,
        Removed,
        Cleared,
        ChargesChanged
    }

    /// <summary>只描述已提交的变化；接收方仍需重读容器，不能凭通知维护另一份效果状态。</summary>
    public readonly struct BuffChange
    {
        public BuffChangeKind Kind
        {
            get;
        }

        public long Handle
        {
            get;
        }

        public BuffChange(BuffChangeKind kind, long handle = 0)
        {
            Kind = kind;
            Handle = handle;
        }
    }

    /// <summary>
    /// 按需取得的显示快照。定义深拷贝以隔离外部修改，绝对到期时间属于原 CombatWorld 时域。
    /// 快照不推进时间、不延长生命周期；下一次显示通知必须重新读取。
    /// </summary>
    public readonly struct ActiveBuffView
    {
        public long Handle
        {
            get;
        }

        public CombatIdentity Source
        {
            get;
        }

        public long Weapon
        {
            get;
        }

        public BuffDefinition Definition
        {
            get;
        }

        public double ExpiresAt
        {
            get;
        }

        public int Charges
        {
            get;
        }

        internal ActiveBuffView(BuffInstance instance)
        {
            Handle = instance.Handle;
            Source = instance.Attack.Source;
            Weapon = instance.Weapon;
            Definition = (BuffDefinition)instance.Definition.Copy();
            ExpiresAt = instance.Expires;
            Charges = instance.Charges;
        }

        public double RemainingAt(double worldTime) => Math.Max(0, ExpiresAt - worldTime);
    }
}
