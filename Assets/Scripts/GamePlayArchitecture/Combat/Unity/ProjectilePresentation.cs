using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>整组弹体已经成功投递后的只读表现快照；同次多发只有一个执行编号。</summary>
    public readonly struct ProjectileShot
    {
        public readonly CombatIdentity Source;
        public readonly long Weapon;
        public readonly long Execution;
        public readonly Vector2 Direction;
        public readonly double Time;
        public readonly double Interval;

        public ProjectileShot(CombatIdentity source, long weapon, long execution, Vector2 direction, double time, double interval)
        {
            Source = source;
            Weapon = weapon;
            Execution = execution;
            Direction = direction;
            Time = time;
            Interval = interval;
        }
    }

    /// <summary>
    /// 可选的投递表现端口。枪口只决定弹体显示的起点，不改变逻辑出生位置、扫掠和射程。
    /// 成功通知不能反向发射或提交伤害；关闭出生时统一清理，避免重开遗留动作。
    /// </summary>
    public interface IProjectilePresentation
    {
        Vector3 GetVisualMuzzle(Vector2 direction, double combatTime);
        void OnProjectileReleased(ProjectileShot shot);
        void ResetCombatPresentation();
    }
}
