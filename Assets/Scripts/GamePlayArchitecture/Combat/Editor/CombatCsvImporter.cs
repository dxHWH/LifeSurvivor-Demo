using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace GamePlayArchitecture.Combat.Editor
{
    /// <summary>正式配置工具。只读表和写定义资产，不创建场景对象、Prefab 或挂载组件。</summary>
    public sealed partial class CombatCsvImporter : EditorWindow
    {
        [SerializeField]
        private string csvFolder = "Assets/CombatConfig/Tables";
        [SerializeField]
        private string outputFolder = "Assets/CombatConfig/Definitions";
        [SerializeField]
        private string catalogPath = "Assets/CombatConfig/CombatCatalog.asset";
        private string _report = "先预检完整表组，再导入；删行仅报告，不删除资产。";
        private Vector2 _scroll;

        [MenuItem("Tools/Gameplay/Combat CSV Import")]
        public static void Open() => GetWindow<CombatCsvImporter>("战斗配置导入");

        private void OnGUI()
        {
            csvFolder = EditorGUILayout.TextField("CSV 文件夹", csvFolder);
            outputFolder = EditorGUILayout.TextField("定义资产文件夹", outputFolder);
            catalogPath = EditorGUILayout.TextField("Catalog 资产", catalogPath);
            if (GUILayout.Button("预检并显示变更"))
            {
                Run(false);
            }

            if (GUILayout.Button("重新预检并整批导入"))
            {
                Run(true);
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.TextArea(_report, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }

        private void Run(bool commit)
        {
            try
            {
                var prepared = Prepare(csvFolder, outputFolder, catalogPath);
                if (commit)
                {
                    prepared.Commit();
                }

                _report = (commit ? "导入完成\n" : "预检通过\n") + prepared.Report;
            }
            catch (Exception error)
            {
                _report = error.Message;
                Debug.LogError("[Combat CSV] " + error.Message);
            }
        }

        /// <summary>无写入预检；所有已有资产按稳定 ID 查询，移动过路径的资产也原位更新。</summary>
        public static PreparedImport Prepare(string tables, string output, string catalog)
        {
            ValidateAssetPath(output, false);
            ValidateAssetPath(catalog, true);
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Import requires Edit Mode.");
            }

            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string file in Directory.GetFiles(tables, "*.csv"))
            {
                files.Add(Path.GetFileName(file), File.ReadAllText(file, new UTF8Encoding(false, true)));
            }

            var existing = FindExisting();
            var incoming = CombatCsv.Read(files, existing.Select(x => x.Definition));
            var plan = new CombatImportPlan(incoming, existing.Select(x => x.Definition));
            var oldCatalog = AssetDatabase.LoadAssetAtPath<CombatCatalogAsset>(catalog);
            if (AssetDatabase.LoadMainAssetAtPath(catalog) != null && oldCatalog == null)
            {
                throw new InvalidOperationException("Catalog path is occupied by another asset.");
            }

            foreach (var definition in plan.Updates)
            {
                if (existing.Any(x => x.Definition.Id == definition.Id))
                {
                    continue;
                }

                string path = output + "/" + definition.Id + ".asset";
                if (AssetDatabase.LoadMainAssetAtPath(path) != null || File.Exists(path))
                {
                    throw new InvalidOperationException("New asset path is occupied: " + path);
                }
            }
            return new PreparedImport(plan, existing, output, catalog, oldCatalog);
        }

        private static CombatDefinitionAsset[] FindExisting() => AssetDatabase.FindAssets("t:CombatDefinitionAsset")
            .Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<CombatDefinitionAsset>).Where(x => x != null).ToArray();

        private static void ValidateAssetPath(string path, bool file)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal) || path.Contains("..") || path.Contains('\\') || (file && !path.EndsWith(".asset", StringComparison.Ordinal)))
            {
                throw new ArgumentException("Use a project-relative Assets/... path: " + path);
            }
        }

        /// <summary>
        /// 提交前保存内存及磁盘快照。预检错误不写入；提交异常回滚数据、文件和新建资产，保留已有 GUID。
        /// beforeWrite 只用于故障注入回归，普通导入不传入。
        /// </summary>
        public sealed class PreparedImport
        {
            private readonly CombatImportPlan _plan;
            private readonly CombatDefinitionAsset[] _existing;
            private readonly string _output;
            private readonly string _catalogPath;
            private readonly CombatCatalogAsset _oldCatalog;
            private bool _committed;

            public string Report => "更新/创建 " + _plan.Updates.Count + " 项\n删行（保留资产）：" + string.Join(", ", _plan.RemovedRows);

            internal PreparedImport(CombatImportPlan plan, CombatDefinitionAsset[] existing, string output, string catalogPath, CombatCatalogAsset oldCatalog)
            {
                _plan = plan;
                _existing = existing;
                _output = output;
                _catalogPath = catalogPath;
                _oldCatalog = oldCatalog;
            }

            public CombatCatalogAsset Commit(Action<int> beforeWrite = null)
            {
                if (_committed)
                {
                    throw new InvalidOperationException("Import plan already committed.");
                }

                if (EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    throw new InvalidOperationException("Import requires Edit Mode.");
                }
                // 预检后用户可能修改来源/资产内容；提交前再次核对，不能依赖过时的授权状态。
                var currentAssets = FindExisting();
                if (currentAssets.Length != _existing.Length || currentAssets.Any(x => !_existing.Contains(x)))
                {
                    throw new InvalidOperationException("Assets changed since preview; prepare the import again.");
                }

                _ = new CombatImportPlan(_plan.Updates, _existing.Select(x => x.Definition));
                if (_oldCatalog == null && (File.Exists(_catalogPath) || AssetDatabase.LoadMainAssetAtPath(_catalogPath) != null))
                {
                    throw new InvalidOperationException("Catalog path was occupied after preview.");
                }

                foreach (var definition in _plan.Updates)
                {
                    if (!_existing.Any(x => x.Definition.Id == definition.Id) && File.Exists(_output + "/" + definition.Id + ".asset"))
                    {
                        throw new InvalidOperationException("New asset path was occupied after preview: " + definition.Id);
                    }
                }

                var json = new Dictionary<UnityEngine.Object, string>();
                var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                var dirty = new HashSet<UnityEngine.Object>();
                foreach (var asset in _existing.Where(x => _plan.Updates.Any(y => y.Id == x.Definition.Id)).Cast<UnityEngine.Object>().Concat(_oldCatalog == null ? Array.Empty<UnityEngine.Object>() : new UnityEngine.Object[]
                {
                    _oldCatalog
                }))
                {
                    json[asset] = EditorJsonUtility.ToJson(asset);
                    string path = AssetDatabase.GetAssetPath(asset);
                    bytes[path] = File.ReadAllBytes(path);
                    if (EditorUtility.IsDirty(asset))
                    {
                        dirty.Add(asset);
                    }
                }
                var created = new List<string>();
                var folders = new List<string>();
                CombatCatalogAsset catalog = _oldCatalog;
                AssetDatabase.StartAssetEditing();
                try
                {
                    EnsureFolder(_output, folders);
                    EnsureFolder(Path.GetDirectoryName(_catalogPath).Replace('\\', '/'), folders);
                    var definitions = _existing.ToDictionary(x => x.Definition.Id, StringComparer.Ordinal);
                    int index = 0;
                    foreach (var definition in _plan.Updates)
                    {
                        beforeWrite?.Invoke(index++);
                        if (!definitions.TryGetValue(definition.Id, out var asset))
                        {
                            asset = CreateAsset(definition);
                            string path = _output + "/" + definition.Id + ".asset";
                            created.Add(path);
                            AssetDatabase.CreateAsset(asset, path);
                            definitions.Add(definition.Id, asset);
                        }
                        asset.SetDefinition(definition);
                        EditorUtility.SetDirty(asset);
                        AssetDatabase.SaveAssetIfDirty(asset);
                    }
                    if (catalog == null)
                    {
                        catalog = CreateInstance<CombatCatalogAsset>();
                        created.Add(_catalogPath);
                        AssetDatabase.CreateAsset(catalog, _catalogPath);
                    }
                    // 保留删行资产及其引用；从表删除不等于从游戏 Catalog 自动删除。
                    catalog.Definitions = definitions.Values.OrderBy(x => x.Definition.Id, StringComparer.Ordinal).ToArray();
                    catalog.CreateRuntimeCatalog();
                    EditorUtility.SetDirty(catalog);
                    AssetDatabase.SaveAssetIfDirty(catalog);
                    _committed = true;
                    return catalog;
                }
                catch
                {
                    foreach (var pair in json)
                    {
                        EditorJsonUtility.FromJsonOverwrite(pair.Value, pair.Key);
                        if (dirty.Contains(pair.Key))
                        {
                            EditorUtility.SetDirty(pair.Key);
                        }
                        else
                        {
                            EditorUtility.ClearDirty(pair.Key);
                        }
                    }
                    foreach (var pair in bytes)
                    {
                        File.WriteAllBytes(pair.Key, pair.Value);
                    }

                    for (int i = created.Count - 1; i >= 0; --i)
                    {
                        AssetDatabase.DeleteAsset(created[i]);
                    }

                    for (int i = folders.Count - 1; i >= 0; --i)
                    {
                        AssetDatabase.DeleteAsset(folders[i]);
                    }

                    throw;
                }
                finally
                {
                    AssetDatabase.StopAssetEditing();
                    AssetDatabase.Refresh();
                }
            }
        }

        private static void EnsureFolder(string path, List<string> created)
        {
            string[] parts = path.Split('/');
            string parent = parts[0];
            for (int i = 1; i < parts.Length; ++i)
            {
                string next = parent + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(parent, parts[i]);
                    created.Add(next);
                }
                parent = next;
            }
        }

        private static CombatDefinitionAsset CreateAsset(Definition definition)
        {
            if (definition is StatDefinition)
            {
                return CreateInstance<CombatStatAsset>();
            }

            if (definition is TagDefinition)
            {
                return CreateInstance<CombatTagAsset>();
            }

            if (definition is RulesDefinition)
            {
                return CreateInstance<CombatRulesAsset>();
            }

            if (definition is CharacterDefinition)
            {
                return CreateInstance<CombatCharacterAsset>();
            }

            if (definition is BuffDefinition)
            {
                return CreateInstance<CombatBuffAsset>();
            }

            if (definition is SkillDefinition)
            {
                return CreateInstance<CombatSkillAsset>();
            }

            if (definition is WeaponDefinition)
            {
                return CreateInstance<CombatWeaponAsset>();
            }

            if (definition is GrowthDefinition)
            {
                return CreateInstance<CombatGrowthAsset>();
            }

            CombatDefinitionAsset extension = null;
            CreateProjectAsset(definition, ref extension);
            if (extension != null)
            {
                return extension;
            }

            throw new ArgumentException("Unsupported definition type.");
        }

        static partial void CreateProjectAsset(Definition definition, ref CombatDefinitionAsset asset);
    }

    [CustomEditor(typeof(CombatCatalogAsset))]
    internal sealed class CombatCatalogInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            if (!GUILayout.Button("校验完整配置（不写入运行状态）"))
            {
                return;
            }

            try
            {
                ((CombatCatalogAsset)target).CreateRuntimeCatalog();
                Debug.Log("[Combat] 配置校验通过。", target);
            }
            catch (Exception error)
            {
                Debug.LogError(error.Message, target);
            }
        }
    }
}
