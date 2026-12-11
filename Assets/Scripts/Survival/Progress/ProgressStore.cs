using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace LifeSurvivor
{
    public interface IProgressStore
    {
        PermanentProgress Load(out string notice);
        void Commit(PermanentProgress expected, PermanentProgress next);
    }

    /// <summary>
    /// 单一存档文件，带版本、校验和与上一版本备份。先 Flush 到临时文件，再原子替换主文件。
    /// 文件锁与完整旧快照比较阻止多个程序覆盖彼此；读写失败不修改内存、不删除有效文件。
    /// </summary>
    public sealed class ProgressStore : IProgressStore
    {
        public string FilePath
        {
            get;
        }

        private const int FormatVersion = 1;
        private const int MaximumBytes = 32 * 1024 * 1024;
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("LSPG");

        public ProgressStore(string path)
        {
            FilePath = Path.GetFullPath(path);
        }

        public PermanentProgress Load(out string notice)
        {
            notice = "";
            using (AcquireLock())
            {
                byte[] main = ReadOptional(FilePath);
                if (main != null)
                {
                    try
                    {
                        return Decode(main);
                    }
                    // 新版本文件不降级为旧备份；IO/权限错误也不伪装成文件不存在。
                    catch (InvalidDataException)
                    {
                    }
                }
                byte[] backup = ReadOptional(FilePath + ".bak");
                if (backup == null)
                {
                    if (main != null)
                    {
                        throw new InvalidDataException("主存档损坏，且没有有效备份。原文件已保留。");
                    }

                    return PermanentProgress.Empty();
                }
                PermanentProgress restored;
                try
                {
                    restored = Decode(backup);
                }
                catch (InvalidDataException error)
                {
                    throw new InvalidDataException("主存档与备份均不可读，未创建空白存档。", error);
                }
                // 恢复之前保留损坏原件；恢复也使用原子替换，不把损坏内容写进有效备份。
                if (main != null)
                {
                    File.Copy(FilePath, FilePath + ".corrupt-" + Guid.NewGuid().ToString("N"));
                }

                WriteAtomic(backup, main != null, false);
                notice = "已恢复上一份有效备份；最近一次进度可能未包含。原文件已保留。";
                return restored;
            }
        }

        public void Commit(PermanentProgress expected, PermanentProgress next)
        {
            if (expected == null || next == null || expected.ProfileId != next.ProfileId || next.Revision != checked(expected.Revision + 1))
            {
                throw new InvalidOperationException("永久进度事务版本无效。");
            }

            byte[] candidate = Encode(next);
            using (AcquireLock())
            {
                byte[] current = ReadOptional(FilePath);
                // 首次提交只允许尚未落盘的零版本；已保存文件丢失时不能静默重建。
                if (current == null ? expected.Revision != 0 || ReadOptional(FilePath + ".bak") != null : !current.SequenceEqual(Encode(expected)))
                {
                    throw new IOException("存档已被其他程序修改或移走，请重新读取后重试。");
                }

                try
                {
                    WriteAtomic(candidate, current != null, true);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    // 某些文件系统可能在替换成功后才报告异常；确认目标确为本事务才返回成功。
                    byte[] committed = ReadOptional(FilePath);
                    if (committed == null || !committed.SequenceEqual(candidate))
                    {
                        throw;
                    }
                }
            }
        }

        private FileStream AcquireLock()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            return new FileStream(FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        private static byte[] ReadOptional(string path)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length > MaximumBytes)
                    {
                        throw new InvalidDataException("存档超出格式容量，文件已保留。");
                    }

                    using (var reader = new BinaryReader(stream))
                    {
                        return reader.ReadBytes(checked((int)stream.Length));
                    }
                }
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
        }

        private void WriteAtomic(byte[] bytes, bool replace, bool keepBackup)
        {
            string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (replace)
                {
                    File.Replace(temporary, FilePath, keepBackup ? FilePath + ".bak" : null);
                }
                else
                {
                    File.Move(temporary, FilePath);
                }
            }
            finally
            {
                // 只清本事务临时文件；清理失败不改变已经提交的结果，也不接触主档/备份。
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        private static byte[] Encode(PermanentProgress state)
        {
            using (var payload = new MemoryStream())
            {
                using (var writer = new BinaryWriter(payload, Encoding.UTF8, true))
                {
                    writer.Write(Magic);
                    writer.Write(FormatVersion);
                    writer.Write(state.ProfileId.ToByteArray());
                    writer.Write(state.Revision);
                    writer.Write(state.Gold);
                    writer.Write(state.Levels.Count);
                    foreach (var pair in state.Levels.OrderBy(x => x.Key, StringComparer.Ordinal))
                    {
                        writer.Write(pair.Key);
                        writer.Write(pair.Value);
                    }
                    writer.Write(state.SettledSessions.Count);
                    foreach (Guid session in state.SettledSessions.OrderBy(x => x))
                    {
                        writer.Write(session.ToByteArray());
                    }
                }
                byte[] body = payload.ToArray();
                if (body.Length > MaximumBytes - 32)
                {
                    throw new InvalidDataException("存档容量已满，原进度保持不变。");
                }

                using (var hash = SHA256.Create())
                {
                    return body.Concat(hash.ComputeHash(body)).ToArray();
                }
            }
        }

        private static PermanentProgress Decode(byte[] bytes)
        {
            try
            {
                if (bytes.Length < 80)
                {
                    throw new InvalidDataException("存档不完整。");
                }

                int length = bytes.Length - 32;
                using (var hash = SHA256.Create())
                {
                    if (!hash.ComputeHash(bytes, 0, length).SequenceEqual(bytes.Skip(length)))
                    {
                        throw new InvalidDataException("存档校验失败。");
                    }
                }

                using (var stream = new MemoryStream(bytes, 0, length, false))
                {
                    using (var reader = new BinaryReader(stream, new UTF8Encoding(false, true)))
                    {
                        if (!reader.ReadBytes(4).SequenceEqual(Magic))
                        {
                            throw new InvalidDataException("存档标记无效。");
                        }

                        if (reader.ReadInt32() != FormatVersion)
                        {
                            throw new NotSupportedException("存档版本不受支持，请使用对应版本的程序。文件未修改。");
                        }

                        Guid profile = new Guid(reader.ReadBytes(16));
                        long revision = reader.ReadInt64();

                        long gold = reader.ReadInt64();
                        if (profile == Guid.Empty || revision < 0 || gold < 0)
                        {
                            throw new InvalidDataException("永久状态无效。");
                        }

                        int count = reader.ReadInt32();
                        if (count < 0 || count > 4096)
                        {
                            throw new InvalidDataException("成长条目数量无效。");
                        }

                        var levels = new Dictionary<string, int>(StringComparer.Ordinal);
                        for (int i = 0; i < count; i++)
                        {
                            string id = reader.ReadString();
                            int level = reader.ReadInt32();
                            if (string.IsNullOrWhiteSpace(id) || id.Length > 256 || level < 0 || levels.ContainsKey(id))
                            {
                                throw new InvalidDataException("成长条目无效。");
                            }

                            levels.Add(id, level);
                        }
                        int sessions = reader.ReadInt32();
                        if (sessions < 0 || (long)sessions * 16 != stream.Length - stream.Position)
                        {
                            throw new InvalidDataException("结算凭据不完整。");
                        }

                        var receipts = new HashSet<Guid>();
                        for (int i = 0; i < sessions; i++)
                        {
                            Guid session = new Guid(reader.ReadBytes(16));
                            if (session == Guid.Empty || !receipts.Add(session))
                            {
                                throw new InvalidDataException("结算凭据无效。");
                            }
                        }
                        return new PermanentProgress(profile, revision, gold, levels, receipts);
                    }
                }
            }
            catch (EndOfStreamException e)
            {
                throw new InvalidDataException("存档不完整。", e);
            }
            catch (ArgumentException e)
            {
                throw new InvalidDataException("存档编码无效。", e);
            }
            catch (FormatException e)
            {
                throw new InvalidDataException("存档编码无效。", e);
            }
        }
    }
}
