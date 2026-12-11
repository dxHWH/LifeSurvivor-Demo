using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;

namespace GamePlayArchitecture.Combat
{
    /// <summary>严格 CSV 解析：支持 UTF-8 BOM、引号逗号、双引号转义及跨行字段；保留真实行号用于诊断。</summary>
    public static partial class CombatCsv
    {
        private sealed class Row
        {
            internal int Line;
            internal string[] Values;
        }

        private sealed class Table
        {
            internal readonly string File;
            internal readonly Type Type;
            internal readonly Type OwnerType;
            internal readonly string Collection;

            internal Table(string file, Type type, Type owner = null, string collection = null)
            {
                File = file;
                Type = type;
                OwnerType = owner;
                Collection = collection;
            }
        }

        private static readonly Table[] Tables = CreateTables();

        private static Table[] CreateTables()
        {
            var tables = new List<Table>
            {
                new Table("stats.csv", typeof(StatDefinition)),
                new Table("rules.csv", typeof(RulesDefinition)),
                new Table("tags.csv", typeof(TagDefinition)),
                new Table("character_tags.csv", typeof(TagReference), typeof(CharacterDefinition), "Tags"),
                new Table("character_skills.csv", typeof(SkillGrantDefinition), typeof(CharacterDefinition), "InitialSkills"),
                new Table("buff_tags.csv", typeof(TagReference), typeof(BuffDefinition), "GrantedTags"),
                new Table("skill_tags.csv", typeof(SkillTagRule), typeof(SkillDefinition), "TagRules"),
                new Table("characters.csv", typeof(CharacterDefinition)),
                new Table("buffs.csv", typeof(BuffDefinition)),
                new Table("skills.csv", typeof(SkillDefinition)),
                new Table("weapons.csv", typeof(WeaponDefinition)),
                new Table("growth.csv", typeof(GrowthDefinition)),
                new Table("factions.csv", typeof(FactionPair), typeof(RulesDefinition), "HostilePairs"),
                new Table("character_stats.csv", typeof(BaseStat), typeof(CharacterDefinition), "Stats"),
                new Table("modifiers.csv", typeof(ModifierDefinition), typeof(BuffDefinition), "Modifiers"),
                new Table("operations.csv", typeof(BuffOperation), typeof(BuffDefinition), "Operations"),
                new Table("entries.csv", typeof(SkillEntry), typeof(SkillDefinition), "Entries"),
                new Table("weapon_stats.csv", typeof(BaseStat), typeof(WeaponDefinition), "Stats")
            };
            AddProjectTables(tables);
            return tables.ToArray();
        }

        static partial void AddProjectTables(List<Table> tables);

        public static IReadOnlyList<string> FileNames => Array.ConvertAll(Tables, x => x.File);

        /// <summary>把整组表解析成暂存定义，所有文件通过语法、引用和算法校验后才交给资产事务。</summary>
        public static List<Definition> Read(IReadOnlyDictionary<string, string> files, IEnumerable<Definition> existing = null)
        {
            var errors = new List<string>();
            var definitions = new List<Definition>();
            var origins = new Dictionary<string, string>(StringComparer.Ordinal);
            var childRows = new List<(Table table, string owner, object value, int line)>();
            foreach (string name in files.Keys)
            {
                if (!Tables.Any(x => x.File == name))
                {
                    errors.Add(name + ": unknown table");
                }
            }

            foreach (var table in Tables)
            {
                if (!files.TryGetValue(table.File, out var contents))
                {
                    errors.Add(table.File + ": required table missing");
                    continue;
                }
                List<Row> rows;
                try
                {
                    rows = Parse(contents, table.File);
                }
                catch (FormatException e)
                {
                    errors.Add(e.Message);
                    continue;
                }
                if (rows.Count == 0)
                {
                    errors.Add(table.File + ": header missing");
                    continue;
                }
                var fields = Fields(table.Type);
                var expected = fields.Select(x => x.Name).ToList();
                if (table.OwnerType != null)
                {
                    expected.Insert(0, "Owner");
                }

                var header = rows[0].Values;
                if (header.Distinct(StringComparer.Ordinal).Count() != header.Length || header.Length != expected.Count || expected.Any(x => !header.Contains(x)))
                {
                    errors.Add(table.File + ":1: columns must be exactly " + string.Join(",", expected));
                    continue;
                }
                for (int i = 1; i < rows.Count; ++i)
                {
                    var row = rows[i];
                    if (row.Values.Length != header.Length)
                    {
                        errors.Add(table.File + ":" + row.Line + ": wrong column count");
                        continue;
                    }
                    var value = Activator.CreateInstance(table.Type);
                    bool valid = true;
                    foreach (var field in fields)
                    {
                        string raw = row.Values[Array.IndexOf(header, field.Name)];
                        try
                        {
                            field.SetValue(value, ConvertValue(raw, field.FieldType));
                        }
                        catch (Exception e) when (e is FormatException || e is OverflowException || e is ArgumentException)
                        {
                            valid = false;
                            errors.Add(table.File + ":" + row.Line + ":" + field.Name + ": " + e.Message);
                        }
                    }
                    if (!valid)
                    {
                        continue;
                    }

                    if (value is Definition definition)
                    {
                        definition.Source = DefinitionSource.Csv;
                        definitions.Add(definition);
                        if (!string.IsNullOrEmpty(definition.Id))
                        {
                            origins[definition.Id] = table.File + ":" + row.Line;
                        }
                    }
                    else
                    {
                        childRows.Add((table, row.Values[Array.IndexOf(header, "Owner")], value, row.Line));
                    }
                }
            }
            // 父定义重复时仍报告，而不是用字典覆盖早先行。
            var parents = new Dictionary<string, Definition>(StringComparer.Ordinal);
            foreach (var definition in definitions)
            {
                if (string.IsNullOrEmpty(definition.Id))
                {
                    errors.Add("definition.Id: required");
                    continue;
                }
                if (parents.ContainsKey(definition.Id))
                {
                    errors.Add(origins[definition.Id] + ":Id: duplicate ID " + definition.Id);
                }
                else
                {
                    parents.Add(definition.Id, definition);
                }
            }
            foreach (var row in childRows)
            {
                if (!parents.TryGetValue(row.owner, out var owner) || owner.GetType() != row.table.OwnerType)
                {
                    errors.Add(row.table.File + ":" + row.line + ":Owner: missing parent " + row.owner);
                    continue;
                }
                var field = owner.GetType().GetField(row.table.Collection);
                var old = (Array)field.GetValue(owner);
                var next = Array.CreateInstance(row.table.Type, old.Length + 1);
                Array.Copy(old, next, old.Length);
                next.SetValue(row.value, old.Length);
                field.SetValue(owner, next);
                // 子条目错误也定位到子表的具体行，而不只给父表 ID。
                origins[owner.Id + "." + row.table.Collection + "[" + old.Length + "]"] = row.table.File + ":" + row.line;
            }
            if (errors.Count == 0)
            {
                var retained = (existing ?? Array.Empty<Definition>()).Where(x => !definitions.Any(y => y.Id == x.Id));
                foreach (string error in CombatCatalog.Validate(definitions.Concat(retained)))
                {
                    var match = origins.Keys.Where(x => error.StartsWith(x + ".", StringComparison.Ordinal) || error.StartsWith(x + ":", StringComparison.Ordinal)).OrderByDescending(x => x.Length).FirstOrDefault();
                    errors.Add((match == null ? "catalog" : origins[match]) + ": " + error);
                }
            }
            if (errors.Count != 0)
            {
                throw new ConfigurationException(errors);
            }

            return definitions;
        }

        /// <summary>导出同一套字段，可用于从以 SO 为源的定义开始建表；不改变编辑来源标记。</summary>
        public static Dictionary<string, string> Write(IEnumerable<Definition> definitions)
        {
            var input = definitions.ToArray();
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var table in Tables)
            {
                var fields = Fields(table.Type);
                var builder = new StringBuilder();
                var header = fields.Select(x => x.Name).ToList();
                if (table.OwnerType != null)
                {
                    header.Insert(0, "Owner");
                }

                Line(builder, header);
                foreach (var definition in input.Where(x => x.GetType() == (table.OwnerType ?? table.Type)).OrderBy(x => x.Id, StringComparer.Ordinal))
                {
                    if (table.OwnerType == null)
                    {
                        Line(builder, fields.Select(x => Format(x.GetValue(definition))));
                    }
                    else
                    {
                        foreach (var child in (Array)definition.GetType().GetField(table.Collection).GetValue(definition))
                        {
                            Line(builder, new[]
                            {
                                definition.Id
                            }.Concat(fields.Select(x => Format(x.GetValue(child)))));
                        }
                    }
                }
                result.Add(table.File, builder.ToString());
            }
            return result;
        }

        private static FieldInfo[] Fields(Type type) => type.GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Where(x => !x.FieldType.IsArray && x.Name != nameof(Definition.Source)).OrderBy(x => x.Name, StringComparer.Ordinal).ToArray();

        private static object ConvertValue(string value, Type type)
        {
            if (type == typeof(string))
            {
                return value;
            }

            if (type == typeof(bool))
            {
                if (value == "true")
                {
                    return true;
                }

                if (value == "false")
                {
                    return false;
                }

                throw new FormatException("expected true or false");
            }
            if (type.IsEnum)
            {
                // 禁止整数绕过枚举名称校验，防止表中出现实际上未实现的策略。
                if (!Enum.GetNames(type).Contains(value))
                {
                    throw new FormatException("unknown strategy " + value);
                }

                return Enum.Parse(type, value);
            }
            if (type == typeof(int))
            {
                return int.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            }

            double number = double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (double.IsNaN(number) || double.IsInfinity(number))
            {
                throw new FormatException("must be finite");
            }

            return number;
        }

        private static string Format(object value)
        {
            if (value == null)
            {
                return "";
            }

            if (value is bool boolean)
            {
                return boolean ? "true" : "false";
            }

            if (value is double number)
            {
                return number.ToString("R", CultureInfo.InvariantCulture);
            }

            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static void Line(StringBuilder builder, IEnumerable<string> values)
        {
            builder.Append(string.Join(",", values.Select(x => x.IndexOfAny(new[]
            {
                ',',
                '"',
                '\r',
                '\n'
            }) < 0 ? x : "\"" + x.Replace("\"", "\"\"") + "\"")));
            builder.Append('\n');
        }

        private static List<Row> Parse(string text, string file)
        {
            if (text == null)
            {
                throw new FormatException(file + ": content missing");
            }

            if (text.Length > 0 && text[0] == '\uFEFF')
            {
                text = text.Substring(1);
            }

            var rows = new List<Row>();
            var values = new List<string>();
            var field = new StringBuilder();
            bool quoted = false;

            bool closed = false;
            int line = 1;

            int start = 1;
            for (int i = 0; i <= text.Length; ++i)
            {
                bool eof = i == text.Length;
                char c = eof ? '\n' : text[i];
                if (quoted)
                {
                    if (eof)
                    {
                        throw new FormatException(file + ":" + start + ": unclosed quoted field");
                    }

                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            field.Append('"');
                            ++i;
                        }
                        else
                        {
                            quoted = false;
                            closed = true;
                        }
                    }
                    else
                    {
                        field.Append(c);
                        if (c == '\n')
                        {
                            ++line;
                        }
                    }
                    continue;
                }
                if (c == ',' || c == '\n' || c == '\r')
                {
                    values.Add(field.ToString());
                    field.Clear();
                    closed = false;
                    if (c == ',')
                    {
                        continue;
                    }

                    if (values.Any(x => x.Length != 0))
                    {
                        rows.Add(new Row
                        {
                            Line = start,
                            Values = values.ToArray()
                        });
                    }

                    values.Clear();
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        ++i;
                    }

                    ++line;
                    start = line;
                }
                else if (closed)
                {
                    throw new FormatException(file + ":" + line + ": unexpected text after closing quote");
                }
                else if (c == '"')
                {
                    if (field.Length != 0)
                    {
                        throw new FormatException(file + ":" + line + ": unexpected quote");
                    }

                    quoted = true;
                }
                else
                {
                    field.Append(c);
                }
            }
            return rows;
        }
    }

    /// <summary>编辑器先创建可审阅计划，再事务提交。删行仅报告；SO 来源与同 ID 类型变化都阻止写入。</summary>
    public sealed class CombatImportPlan
    {
        public readonly IReadOnlyList<Definition> Updates;
        public readonly IReadOnlyList<string> RemovedRows;

        public CombatImportPlan(IEnumerable<Definition> incoming, IEnumerable<Definition> existing)
        {
            var next = incoming.ToArray();
            var previous = existing.ToArray();
            var errors = CombatCatalog.Validate(next.Concat(previous.Where(x => x != null && !next.Any(y => y.Id == x.Id))));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var old in previous)
            {
                if (old == null || string.IsNullOrEmpty(old.Id))
                {
                    errors.Add("existing asset: missing definition/ID");
                    continue;
                }
                if (!seen.Add(old.Id))
                {
                    errors.Add(old.Id + ": duplicate existing asset ID");
                }

                var update = next.FirstOrDefault(x => x.Id == old.Id);
                if (update == null)
                {
                    continue;
                }

                if (old.Source != DefinitionSource.Csv)
                {
                    errors.Add(old.Id + ": owned by ScriptableObject; explicitly change its editing source before importing");
                }

                if (old.GetType() != update.GetType())
                {
                    errors.Add(old.Id + ": definition type cannot change for an existing stable ID");
                }
            }
            if (errors.Count != 0)
            {
                throw new ConfigurationException(errors);
            }

            Updates = next.Select(x => x.Copy()).ToArray();
            RemovedRows = previous.Where(x => x.Source == DefinitionSource.Csv && !next.Any(y => y.Id == x.Id)).Select(x => x.Id).ToArray();
        }
    }
}
