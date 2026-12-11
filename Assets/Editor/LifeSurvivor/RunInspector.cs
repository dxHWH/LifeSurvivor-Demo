using System;
using GamePlayArchitecture.Combat;
using UnityEditor;
using UnityEngine;

namespace LifeSurvivor.Editor
{
    /// <summary>正式只读运行观察，不执行统计、奖励、伤害或调试升级；每次绘制直接读取原数据。</summary>
    [CustomEditor(typeof(ATopDownGameMode))]
    public sealed class RunInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var mode = (ATopDownGameMode)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("本局数据（只读）", EditorStyles.boldLabel);
            Read("界面状态", mode.Phase);
            Read("已暂停", mode.IsPaused);
            var progress = mode.Progress;
            if (progress == null)
            {
                Read("对局", "尚未开始");
                return;
            }
            Read("会话", progress.SessionId);
            Read("存活时间", SurvivalUI.FormatTime(mode.SurvivalSeconds));
            Read("等级", progress.Level);
            Read("累计经验", progress.Experience);
            Read("当前 / 升级所需经验", progress.CurrentExperience + " / " + progress.NextLevelExperience);
            Read("金币", progress.Gold);
            Read("总击杀 / 精英 / 大 Boss", progress.Kills + " / " + progress.EliteKills + " / " + progress.BossKills);
            if (mode.Enemies?.Waves != null)
            {
                Read("轮次 / 本轮秒数", mode.Enemies.Waves.Round + " / " + mode.Enemies.Waves.RoundTime.ToString("0.00"));
                Read("阶段", mode.Enemies.Waves.StageId);
                Read("敌人占用槽位", mode.Enemies.EnemyCount);
                Read("待投放普通 / Boss", mode.Enemies.Waves.PendingNormal + " / " + mode.Enemies.Waves.Bosses.Count);
            }
            Read("地面物品", mode.Drops?.ActivePickups ?? 0);
            var skills = mode.PlayerSkills?.Runtime;
            if (skills != null)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("玩家技能（只读）", EditorStyles.boldLabel);
                Read("手雷 / 上限", skills.Grenades + " / " + skills.GrenadeCapacity);
                Read("正在闪避", skills.IsDodging);
                Read("闪避冷却（秒）", Math.Max(0, skills.DodgeCooldownEndsAt - skills.Owner.World.Time).ToString("0.00"));
                Read("投掷冷却（秒）", Math.Max(0, skills.GrenadeCooldownEndsAt - skills.Owner.World.Time).ToString("0.00"));
                Read("场上手雷", mode.PlayerSkills.ActiveGrenades);
            }
            var combat = mode.PlayerCombat;
            if (combat != null && combat.Runtime != null)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("玩家最终属性（直接读取 StatSet）", EditorStyles.boldLabel);
                Read("当前生命", combat.Runtime.Health);
                foreach (StatRole role in Enum.GetValues(typeof(StatRole)))
                {
                    if (role != StatRole.Custom)
                    {
                        Read(SurvivalUI.StatName(role), combat.Runtime.Stats.Get(role));
                    }
                }

                if (combat.Weapon != null)
                {
                    EditorGUILayout.LabelField("当前武器最终属性", EditorStyles.boldLabel);
                    foreach (var role in new[]
                    {
                        StatRole.Attack,
                        StatRole.AttackFrequency,
                        StatRole.ProjectileCount,
                        StatRole.ExtraPierce,
                        StatRole.Range,
                        StatRole.ProjectileSpeed
                    })
                    {
                        Read(SurvivalUI.StatName(role), combat.Runtime.Stats.Get(role, combat.Weapon.Instance));
                    }

                    double frequency = combat.Runtime.Stats.Get(StatRole.AttackFrequency, combat.Weapon.Instance);
                    Read("攻击间隔（秒）", frequency > 0 ? (1 / frequency).ToString("0.###") : "暂停发射");
                    foreach (var entry in mode.Growth.RunLevels)
                    {
                        Read(entry.Key, entry.Value);
                    }
                }
            }
            if (Application.isPlaying)
            {
                Repaint();
            }
        }

        private static void Read(string name, object value) => EditorGUILayout.LabelField(name, value?.ToString() ?? "—");
    }
}
