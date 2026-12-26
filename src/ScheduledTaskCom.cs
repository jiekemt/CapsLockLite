using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Xml;

namespace CapsLockLite
{
    // Direct vtable calls to the in-box Task Scheduler 2.0 automation server.
    // The IDispatch slots are present explicitly because these dual interfaces
    // inherit them before their own methods; no script host or shell is involved.
    [ComImport, Guid("00020400-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    internal interface IDispatchCom
    {
        [PreserveSig] int GetTypeInfoCount(out uint count);
        [PreserveSig] int GetTypeInfo(uint index, uint lcid, out IntPtr info);
        [PreserveSig] int GetIDsOfNames(ref Guid riid, [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPStr)] string[] names, uint count, uint lcid, [MarshalAs(UnmanagedType.LPArray)] int[] ids);
        [PreserveSig] int Invoke(int member, ref Guid riid, uint lcid, ushort flags, IntPtr parameters, IntPtr result, IntPtr exception, out int argumentError);
    }

    [ComImport, Guid("2FABA4C7-4DA9-4013-9697-20CC3FD40F85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    internal interface ITaskServiceCom
    {
        [PreserveSig] int GetFolder([MarshalAs(UnmanagedType.BStr)] string path, out ITaskFolderCom folder);
        [PreserveSig] int GetRunningTasks(int flags, out IntPtr tasks);
        [PreserveSig] int NewTask(uint flags, out IntPtr definition);
        [PreserveSig] int Connect([MarshalAs(UnmanagedType.Struct)] object server, [MarshalAs(UnmanagedType.Struct)] object user, [MarshalAs(UnmanagedType.Struct)] object domain, [MarshalAs(UnmanagedType.Struct)] object password);
    }

    [ComImport, Guid("8CFAC062-A080-4C15-9A88-AA7C2AF80DFC"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    internal interface ITaskFolderCom
    {
        [PreserveSig] int get_Name(out string name);
        [PreserveSig] int get_Path(out string path);
        [PreserveSig] int GetFolder([MarshalAs(UnmanagedType.BStr)] string path, out ITaskFolderCom folder);
        [PreserveSig] int GetFolders(int flags, out IntPtr folders);
        [PreserveSig] int CreateFolder([MarshalAs(UnmanagedType.BStr)] string name, [MarshalAs(UnmanagedType.Struct)] object sddl, out ITaskFolderCom folder);
        [PreserveSig] int DeleteFolder([MarshalAs(UnmanagedType.BStr)] string name, int flags);
        [PreserveSig] int GetTask([MarshalAs(UnmanagedType.BStr)] string path, out IRegisteredTaskCom task);
        [PreserveSig] int GetTasks(int flags, out IntPtr tasks);
        [PreserveSig] int DeleteTask([MarshalAs(UnmanagedType.BStr)] string name, int flags);
        [PreserveSig] int RegisterTask([MarshalAs(UnmanagedType.BStr)] string path, [MarshalAs(UnmanagedType.BStr)] string xml, int flags,
            [MarshalAs(UnmanagedType.Struct)] object user, [MarshalAs(UnmanagedType.Struct)] object password, int logonType, [MarshalAs(UnmanagedType.Struct)] object sddl, out IRegisteredTaskCom task);
    }

    [ComImport, Guid("9C86F320-DEE3-4DD1-B972-A303F26B061E"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    internal interface IRegisteredTaskCom
    {
        [PreserveSig] int get_Name(out string name);
        [PreserveSig] int get_Path(out string path);
        [PreserveSig] int get_State(out int state);
        [PreserveSig] int get_Enabled(out short enabled);
        [PreserveSig] int put_Enabled(short enabled);
        [PreserveSig] int Run([MarshalAs(UnmanagedType.Struct)] object parameters, out IntPtr instance);
        [PreserveSig] int RunEx([MarshalAs(UnmanagedType.Struct)] object parameters, int flags, int sessionId, [MarshalAs(UnmanagedType.BStr)] string user, [MarshalAs(UnmanagedType.Struct)] object values, out IntPtr instance);
        [PreserveSig] int GetInstances(int flags, out IntPtr instances);
        [PreserveSig] int get_LastRunTime(out double value);
        [PreserveSig] int get_LastTaskResult(out int value);
        [PreserveSig] int get_NumberOfMissedRuns(out int value);
        [PreserveSig] int get_NextRunTime(out double value);
        [PreserveSig] int get_Definition(out IntPtr definition);
        [PreserveSig] int get_Xml(out string xml);
    }

    internal sealed class ScheduledTaskComBackend : IStartupTaskBackend
    {
        private const int MissingFile = unchecked((int)0x80070002);
        private const int NotFound = unchecked((int)0x80070490);

        private static string Describe(Exception ex)
        {
            COMException ce = ex as COMException;
            string msg = (ex.Message ?? "").Trim();
            if (ce != null) msg += " (0x" + unchecked((uint)ce.ErrorCode).ToString("X8") + ")";
            return msg;
        }

        private static void Check(int hr)
        {
            if (hr < 0) throw Marshal.GetExceptionForHR(hr);
        }

        private static void Release(object value)
        {
            if (value == null || !Marshal.IsComObject(value)) return;
            try { while (Marshal.ReleaseComObject(value) > 0) { } } catch { }
        }

        private static ITaskServiceCom Connect()
        {
            Type type = Type.GetTypeFromProgID("Schedule.Service");
            if (type == null) throw new InvalidOperationException("此系统没有 Task Scheduler COM 服务。");
            ITaskServiceCom service = (ITaskServiceCom)Activator.CreateInstance(type);
            try { Check(service.Connect(null, null, null, null)); }
            catch { Release(service); throw; }
            return service;
        }

        private static ITaskFolderCom Root(ITaskServiceCom service)
        {
            ITaskFolderCom folder = null;
            Check(service.GetFolder("\\", out folder));
            return folder;
        }

        private static string ChildText(XmlElement parent, string name)
        {
            if (parent == null) return "";
            foreach (XmlNode n in parent.ChildNodes)
            {
                XmlElement e = n as XmlElement;
                if (e != null && string.Equals(e.LocalName, name, StringComparison.OrdinalIgnoreCase)) return e.InnerText == null ? "" : e.InnerText;
            }
            return "";
        }

        private static XmlElement Child(XmlElement parent, string name)
        {
            if (parent == null) return null;
            foreach (XmlNode n in parent.ChildNodes)
            {
                XmlElement e = n as XmlElement;
                if (e != null && string.Equals(e.LocalName, name, StringComparison.OrdinalIgnoreCase)) return e;
            }
            return null;
        }

        private static int ChildCount(XmlElement parent)
        {
            if (parent == null) return 0;
            int count = 0; foreach (XmlNode n in parent.ChildNodes) if (n is XmlElement) count++; return count;
        }

        private static bool BoolText(string value, bool fallback)
        {
            bool parsed; return bool.TryParse(value, out parsed) ? parsed : fallback;
        }

        /// <summary>Interpret the schema-1.2 XML Windows actually stored. Missing
        /// RunLevel/Enabled/Arguments elements mean LeastPrivilege/enabled/empty.
        /// Every count comes from the stored document, not from our intended input.</summary>
        private static void Parse(string xml, bool enabled, StartupTaskSnapshot s)
        {
            XmlDocument doc = new XmlDocument(); doc.LoadXml(xml);
            XmlElement root = doc.DocumentElement; if (root == null) throw new InvalidDataException("计划任务没有定义。");
            s.SchemaVersion = root.GetAttribute("version");
            XmlElement reg = Child(root, "RegistrationInfo");
            s.Author = ChildText(reg, "Author"); s.Description = ChildText(reg, "Description");
            XmlElement principals = Child(root, "Principals"), principal = Child(principals, "Principal");
            s.PrincipalUser = ChildText(principal, "UserId");
            string logon = ChildText(principal, "LogonType");
            s.LogonType = string.Equals(logon, "InteractiveToken", StringComparison.OrdinalIgnoreCase) ? 3 : -1;
            string run = ChildText(principal, "RunLevel");
            s.RunLevel = string.IsNullOrEmpty(run) || string.Equals(run, "LeastPrivilege", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
            XmlElement settings = Child(root, "Settings");
            s.Hidden = BoolText(ChildText(settings, "Hidden"), false);
            s.DisallowStartOnBatteries = BoolText(ChildText(settings, "DisallowStartIfOnBatteries"), true);
            s.StopOnBattery = BoolText(ChildText(settings, "StopIfGoingOnBatteries"), true);
            string limit = ChildText(settings, "ExecutionTimeLimit");
            s.ExecutionTimeLimit = string.IsNullOrEmpty(limit) ? "PT72H" : limit;
            XmlElement triggers = Child(root, "Triggers");
            s.TriggerCount = ChildCount(triggers);
            if (triggers != null)
            {
                foreach (XmlNode n in triggers.ChildNodes)
                {
                    XmlElement tr = n as XmlElement; if (tr == null) continue;
                    s.TriggerType = string.Equals(tr.LocalName, "LogonTrigger", StringComparison.OrdinalIgnoreCase) ? 9 : -1;
                    s.TriggerEnabled = BoolText(ChildText(tr, "Enabled"), true);
                    s.TriggerUser = ChildText(tr, "UserId"); s.TriggerDelay = ChildText(tr, "Delay"); break;
                }
            }
            XmlElement actions = Child(root, "Actions");
            s.ActionCount = ChildCount(actions);
            if (actions != null)
            {
                foreach (XmlNode n in actions.ChildNodes)
                {
                    XmlElement ac = n as XmlElement; if (ac == null) continue;
                    s.ActionType = string.Equals(ac.LocalName, "Exec", StringComparison.OrdinalIgnoreCase) ? 0 : -1;
                    s.Executable = ChildText(ac, "Command"); s.Arguments = ChildText(ac, "Arguments"); break;
                }
            }
            s.Enabled = enabled; s.Xml = xml;
        }

        public StartupTaskSnapshot Read(string taskName)
        {
            StartupTaskSnapshot s = new StartupTaskSnapshot(); ITaskServiceCom service = null; ITaskFolderCom folder = null; IRegisteredTaskCom task = null; string stage = "connect";
            try
            {
                service = Connect(); stage = "root"; folder = Root(service);
                stage = "get"; int hr = folder.GetTask(taskName, out task);
                if (hr == MissingFile || hr == NotFound) return s;
                Check(hr);
                s.Exists = true;
                short enabled; Check(task.get_Enabled(out enabled));
                string xml; Check(task.get_Xml(out xml));
                Parse(xml, enabled != 0, s);
            }
            catch (Exception ex) { s.Exists = false; s.Error = "无法读取计划任务[" + stage + "]：" + Describe(ex); }
            finally { Release(task); Release(folder); Release(service); }
            return s;
        }

        // TASK_CREATE_OR_UPDATE = 6, TASK_LOGON_INTERACTIVE_TOKEN = 3.
        // The XML principal carries the current user SID and InteractiveToken;
        // no password is ever supplied or stored.
        private static bool RegisterXml(string taskName, string xml, string userId, out string error)
        {
            error = ""; ITaskServiceCom service = null; ITaskFolderCom folder = null; IRegisteredTaskCom task = null;
            try
            {
                service = Connect(); folder = Root(service);
                int hr = folder.RegisterTask(taskName, xml, 6, null, null, 3, null, out task);
                Check(hr); return true;
            }
            catch (Exception ex) { error = Describe(ex); return false; }
            finally { Release(task); Release(folder); Release(service); }
        }

        public bool Register(StartupTaskSpec spec, out string error)
        { return RegisterXml(spec.TaskName, StartupTaskRules.BuildXml(spec), spec.Author, out error); }

        public bool Restore(string taskName, string xml, string userId, out string error)
        { return RegisterXml(taskName, xml, userId, out error); }

        public bool Delete(string taskName, out string error)
        {
            error = ""; ITaskServiceCom service = null; ITaskFolderCom folder = null;
            try
            {
                service = Connect(); folder = Root(service);
                int hr = folder.DeleteTask(taskName, 0);
                if (hr == MissingFile || hr == NotFound) return true;
                Check(hr); return true;
            }
            catch (Exception ex) { error = Describe(ex); return false; }
            finally { Release(folder); Release(service); }
        }
    }
}
