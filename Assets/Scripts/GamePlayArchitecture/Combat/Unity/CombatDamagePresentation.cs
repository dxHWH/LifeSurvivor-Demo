namespace GamePlayArchitecture.Combat
{
    /// <summary>实际扣血与死亡的可选显示端口。只读结果；不能回调伤害、延迟死亡或占用角色池。</summary>
    public interface ICombatDamagePresentation
    {
        void BeginFeedback(CombatantBehaviour source);
        void OnDamage(DamageResult result);
        void OnDeath(DamageResult result);
        void EndFeedback();
    }
}
