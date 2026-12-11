using System;
using System.Collections.Generic;

namespace GamePlayArchitecture.Combat
{
    /// <summary>一份 Buff 对应一个句柄。整份替换后只通知一次；监听者永远看不到临时撤销状态。</summary>
    public sealed class StatSet
    {
        private sealed class Contribution
        {
            internal long Weapon;
            internal ModifierDefinition[] Modifiers;
        }

        private readonly CombatCatalog _catalog;
        private readonly Dictionary<string, double> _base = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly Dictionary<long, Contribution> _contributions = new Dictionary<long, Contribution>();
        private readonly Dictionary<long, Dictionary<string, double>> _weapons = new Dictionary<long, Dictionary<string, double>>();
        private long _nextHandle;
        private long _nextWeapon;

        public event Action Changed;

        public StatSet(CombatCatalog catalog, BaseStat[] values)
        {
            _catalog = catalog;
            foreach (var value in values)
            {
                _base.Add(value.Stat, value.Value);
            }
        }

        public long AddWeapon(BaseStat[] values)
        {
            var bases = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var value in values)
            {
                bases.Add(value.Stat, value.Value);
            }

            long id = checked(++_nextWeapon);
            _weapons.Add(id, bases);
            return id;
        }

        public bool HasWeapon(long id) => _weapons.ContainsKey(id);

        public void RemoveWeapon(long id)
        {
            if (!_weapons.Remove(id))
            {
                return;
            }
            // 该实例的专属贡献不能流入之后添加的同类武器；实例 ID 不重复使用。
            var remove = new List<long>();
            foreach (var pair in _contributions)
            {
                if (pair.Value.Weapon == id)
                {
                    remove.Add(pair.Key);
                }
            }

            foreach (long handle in remove)
            {
                _contributions.Remove(handle);
            }

            Changed?.Invoke();
        }

        public long NewHandle() => checked(++_nextHandle);

        public void Replace(long handle, ModifierDefinition[] modifiers, long weapon)
        {
            if (handle <= 0 || handle > _nextHandle)
            {
                throw new ArgumentOutOfRangeException(nameof(handle));
            }

            foreach (var item in modifiers)
            {
                Numbers.RequireFinite(item.Value, nameof(item.Value));
                if (item.Scope == ModifierScope.WeaponInstance && !HasWeapon(weapon))
                {
                    throw new InvalidOperationException("A weapon-scoped Buff needs a live weapon instance.");
                }
            }
            _contributions[handle] = new Contribution
            {
                Weapon = weapon,
                Modifiers = Array.ConvertAll(modifiers, x => x.Copy())
            };
            Changed?.Invoke();
        }

        public void Remove(long handle)
        {
            if (_contributions.Remove(handle))
            {
                Changed?.Invoke();
            }
        }

        public void Clear()
        {
            _contributions.Clear();
            Changed?.Invoke();
        }

        public double Get(StatRole role, long weapon = 0) => Get(_catalog.Stat(role).Id, weapon);

        public double Get(string stat, long weapon = 0)
        {
            double value;
            if (weapon != 0 && !_weapons.ContainsKey(weapon))
            {
                throw new InvalidOperationException("Expired weapon instance.");
            }

            if (weapon == 0 || !_weapons[weapon].TryGetValue(stat, out value))
            {
                if (!_base.TryGetValue(stat, out value))
                {
                    throw new InvalidOperationException("Missing base stat: " + stat);
                }
            }

            return GetWithBase(stat, value, weapon);
        }

        /// <summary>使用明确传入的基础值计算属性，仍聚合当前武器上的同一份 Buff 贡献。</summary>
        public double GetWithBase(string stat, double value, long weapon)
        {
            Numbers.RequireFinite(value, nameof(value));
            if (weapon != 0 && !_weapons.ContainsKey(weapon))
            {
                throw new InvalidOperationException("Expired weapon instance.");
            }

            double flat = 0;

            double percent = 0;
            foreach (var contribution in _contributions.Values)
            {
                foreach (var item in contribution.Modifiers)
                {
                    if (item.Stat != stat || !Applies(item.Scope, contribution.Weapon, weapon))
                    {
                        continue;
                    }

                    if (item.Operation == ModifierOperation.Flat)
                    {
                        flat += item.Value;
                    }
                    else if (item.Operation == ModifierOperation.Percent)
                    {
                        percent += item.Value;
                    }
                }
            }

            return _catalog.Get<StatDefinition>(stat).Constrain((value + flat) * (1 + percent));
        }

        public double RemainingDamage(double baseReduction, double cap)
        {
            double remaining = 1 - Numbers.Clamp(baseReduction, 0, cap);
            foreach (var contribution in _contributions.Values)
            {
                foreach (var item in contribution.Modifiers)
                {
                    if (item.Operation == ModifierOperation.IndependentReduction && item.Scope == ModifierScope.Character)
                    {
                        remaining *= 1 - Numbers.Clamp(item.Value, 0, cap);
                    }
                }
            }

            return Math.Max(1 - cap, remaining);
        }

        private static bool Applies(ModifierScope scope, long boundWeapon, long queryWeapon)
        {
            if (queryWeapon == 0)
            {
                return scope == ModifierScope.Character;
            }

            return scope == ModifierScope.AllWeapons || (scope == ModifierScope.WeaponInstance && boundWeapon == queryWeapon);
        }
    }
}
