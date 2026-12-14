// rc.exe - create links: one link per selected item, same name, inside the destination folder.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Rc
{
    public class LinkJob : Job
    {
        static readonly Dictionary<string, string> TypeName = new Dictionary<string, string>
        {
            { "symlink", "symbolic link" }, { "hard", "hard link" }, { "junction", "junction" }
        };

        class Pending { public string Name, Link, Src, Why; public bool IsDir; }

        static string Cmd { get { return Path.Combine(Environment.SystemDirectory, "cmd.exe"); } }

        static string Junction(string link, string target)
        {
            var psi = new ProcessStartInfo(Cmd, "/c mklink /J " + Q(link) + " " + Q(target))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = OemEncoding, StandardErrorEncoding = OemEncoding
            };
            using (var p = Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode == 0 && Directory.Exists(link)) return null;
                var last = output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
                return last ?? ("mklink /J failed (code " + p.ExitCode + ")");
            }
        }

        protected override void Execute()
        {
            string dest = Spec.Destination;
            string type = string.IsNullOrEmpty(Spec.LinkType) ? "auto" : Spec.LinkType;
            S.Phase = "Preparing...";
            if (!Directory.Exists(dest)) throw new Exception("Folder not found: " + dest);

            S.Phase = "Creating links";
            int made = 0, failed = 0, skipped = 0, i = 0, total = Spec.Paths.Count;
            var needAdmin = new List<Pending>();
            bool cancelled = false;

            foreach (var raw in Spec.Paths)
            {
                if (S.Cancel) { cancelled = true; break; }
                S.WaitIfPaused();
                i++;
                S.Pct = (i - 1) * 100.0 / total;
                S.Status = string.Format("item {0} of {1}", i, total);

                bool isDir = Directory.Exists(raw);
                if (!isDir && !File.Exists(raw)) { S.Add(LogKind.Warn, "Not found, skipped: " + raw); skipped++; continue; }
                string src = Path.GetFullPath(raw);
                string name = Path.GetFileName(src.TrimEnd('\\'));
                if (name.Length == 0) name = "Drive_" + src.Substring(0, 1);
                string link = Path.Combine(dest, name);
                S.FileName = name;

                if (string.Equals(link.TrimEnd('\\'), src.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                { S.Add(LogKind.Warn, name + " - skipped, the link would replace the original itself"); skipped++; continue; }
                if (File.Exists(link) || Directory.Exists(link))
                { S.Add(LogKind.Warn, name + " - skipped, something with that name already exists in the destination"); skipped++; continue; }

                string[] order;
                switch (type)
                {
                    case "symlink": order = new[] { "symlink" }; break;
                    case "hard": order = new[] { "hard" }; break;
                    case "junction": order = new[] { "junction" }; break;
                    default: order = isDir ? new[] { "symlink", "junction" } : new[] { "symlink", "hard" }; break;
                }

                bool ok = false, symNeedsAdmin = false;
                var errs = new List<string>();
                foreach (var t in order)
                {
                    if (t == "hard" && isDir) { errs.Add("hard links only work for files"); continue; }
                    if (t == "junction" && !isDir) { errs.Add("junctions only work for folders"); continue; }
                    string err = null;
                    if (t == "symlink")
                    {
                        int code = Native.Symlink(link, src, isDir);
                        if (code != 0) { err = Native.ErrorText(code); if (code == 1314) symNeedsAdmin = true; }
                    }
                    else if (t == "hard")
                    {
                        int code = Native.Hardlink(link, src);
                        if (code != 0) err = code == 17 ? "hard links only work on the same drive" : Native.ErrorText(code);
                    }
                    else err = Junction(link, src);

                    if (err == null)
                    {
                        ok = true;
                        string note = t != order[0] ? " - symbolic link not allowed, used a " + TypeName[t] + " instead" : "";
                        S.Add(LogKind.Ok, name + "  →  " + src + Util.Dot + "(" + TypeName[t] + ")" + note);
                        break;
                    }
                    errs.Add(TypeName[t] + ": " + err);
                }
                if (ok) made++;
                else if (symNeedsAdmin) needAdmin.Add(new Pending { Name = name, Link = link, Src = src, IsDir = isDir, Why = string.Join("; ", errs) });
                else { failed++; S.Add(LogKind.Err, name + " - " + string.Join("; ", errs)); }
            }

            // ---- symbolic links that need admin rights: one UAC prompt for all of them
            if (!cancelled && needAdmin.Count > 0)
            {
                string list = string.Join("\r\n", needAdmin.Take(10).Select(x => "   " + x.Name));
                string q = needAdmin.Count + " symbolic link(s) need administrator rights (or Windows Developer Mode):\r\n\r\n" + list +
                           "\r\n\r\nCreate them as administrator? Windows will ask for permission once.";
                if (S.Ask(q))
                {
                    string tmp = Path.Combine(Path.GetTempPath(), "rc-mklink-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".cmd");
                    var sb = new StringBuilder("\r\n@echo off\r\nchcp 65001 >nul\r\n");
                    foreach (var x in needAdmin) sb.AppendFormat("mklink {0}\"{1}\" \"{2}\"\r\n", x.IsDir ? "/D " : "", x.Link, x.Src);
                    File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                    try
                    {
                        S.Phase = "Waiting for administrator permission...";
                        var psi = new ProcessStartInfo(Cmd, "/c " + Q(tmp)) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
                        using (var p = Process.Start(psi)) p.WaitForExit();
                    }
                    catch { S.Add(LogKind.Warn, "Administrator permission was not given."); }
                    try { File.Delete(tmp); } catch { }
                    foreach (var x in needAdmin)
                    {
                        bool exists = x.IsDir ? Directory.Exists(x.Link) : File.Exists(x.Link);
                        bool isLink = false;
                        try { isLink = exists && (File.GetAttributes(x.Link) & FileAttributes.ReparsePoint) != 0; } catch { }
                        if (isLink) { made++; S.Add(LogKind.Ok, x.Name + "  →  " + x.Src + Util.Dot + "(symbolic link, as administrator)"); }
                        else
                        {
                            failed++;
                            string hint = x.Src.Length > 1 && x.Src[1] == ':' && new DriveInfo(x.Src.Substring(0, 1)).DriveType == DriveType.Network
                                ? " (mapped network drives are not visible to administrator - use the \\\\server\\share path)" : "";
                            S.Add(LogKind.Err, x.Name + " - could not be created" + hint);
                        }
                    }
                }
                else foreach (var x in needAdmin) { failed++; S.Add(LogKind.Err, x.Name + " - " + x.Why); }
            }

            S.Pct = 100;
            S.Status = "";
            if (cancelled) S.Finish("cancelled", string.Format("Cancelled - {0} of {1} link(s) created.", made, total));
            else if (failed > 0) S.Finish("error", string.Format("{0} of {1} link(s) created, {2} failed.", made, total, failed));
            else if (skipped > 0) S.Finish("warn", string.Format("{0} link(s) created, {1} skipped.", made, skipped));
            else S.Finish("ok", string.Format("Done - {0} link(s) created in {1}.", made, dest));
        }
    }
}
