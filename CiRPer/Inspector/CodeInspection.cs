using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;

namespace CrpInspector;

// One result per PE occurrence. The table layout and section mapper come from PeImage.
internal sealed class CodeInspection
{
    internal int Calls { get; private set; }
    internal bool Incomplete { get; private set; }
    internal string Summary { get; private set; }
    internal string Coverage { get; private set; }
    internal readonly List<string> Details = new();
    internal List<(string Source, string Target, bool Interface)> Api;
    internal int ApiCount;
    internal string ApiIssue;
    internal string Identity, GameApi, GraphIssue;
    internal (string Key, string Example)[] Dependencies;
    internal readonly Dictionary<string, int> AiTypes = new();
    internal readonly Dictionary<int, (int Size, string Name)> Embedded = new();
    internal readonly HashSet<string> Hints = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<int, (string Module, string Name, bool Exact, string Site)> Imports;
    internal string ImportIssue, HintIssue;

    // Only the framework opcode catalogue is reflected. No type from the image is loaded.
    private static readonly Dictionary<int, OpCode> Opcodes = new();
    static CodeInspection()
    {
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            if (field.GetValue(null) is OpCode op && op.OpCodeType != OpCodeType.Nternal)
                Opcodes[unchecked((ushort)op.Value)] = op;
    }

    private static int Compressed(Reader r)
    {
        int first = r.U8();
        if (first < 128) return first;
        if (first < 192) return ((first & 63) << 8) | r.U8();
        if (first < 224) return ((first & 31) << 24) | (r.U8() << 16) | (r.U8() << 8) | r.U8();
        throw new InvalidDataException();
    }

    // One bit per operation, independent of presentation limits or method order.
    internal int Operations { get; private set; }
    private static readonly string[] Categories =
    {
        "File read", "File write", "File or directory deletion", "File system change", "File open",
        "Shared file read", "Data retrieval", "Data upload", "Data request", "Network download", "Network upload",
        "Network request", "Network request stream", "Network connection", "Network send",
        "Network receive", "Network name lookup", "Network email send", "Process start",
        "Dynamic code loading", "Indirect invocation", "Indirect call", "Native code transition",
        "Native interop bridge", "Native library load"
    };

    private static int Bit(string operation) => 1 << Array.IndexOf(Categories, operation);

    internal static string Describe(int mask)
    {
        var text = new StringBuilder();
        for (int i = 0; i < Categories.Length; i++)
            if ((mask & (1 << i)) != 0)
            {
                if (text.Length != 0) text.Append(" · ");
                text.Append(Categories[i]);
            }
        return text.ToString();
    }

    // Describe the literal's form only. Never return the address, path or credentials.
    private static (string Category, string Scope) Origin(string text)
    {
        bool Starts(string prefix) => text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        foreach (char c in text) if (char.IsControl(c)) return default;
        if (Starts(@"\\") || Starts("file://"))
        {
            if (Starts(@"\\?\") || Starts(@"\\.\") ||
                !Uri.TryCreate(text, UriKind.Absolute, out var file) || !file.IsFile) return default;
            if (file.Host.Length != 0 && file.AbsolutePath.Length > 1)
                return ("Shared file read", "Network share path. Network scope unknown.");
            if (Starts("file:///") && text.Length > 10 && text[9] == ':' && text[10] == '/' &&
                text[8] is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') && file.Host.Length == 0)
                return ("File read", "Local file URI.");
            return default;
        }
        if (!(Starts("http://") || Starts("https://")) || text.Contains("\\") ||
            !Uri.TryCreate(text, UriKind.Absolute, out var u) ||
            u.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
            return default;
        const string download = "Network download";
        if (!IPAddress.TryParse(u.Host.Trim('[', ']'), out var ip))
            return (download, "Hostname found. Network scope unknown.");
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return (download, "Loopback address.");
        var b = ip.GetAddressBytes();
        if (b.Length == 4)
        {
            if (b[0] == 100 && b[1] is >= 64 and <= 127) return (download, "Shared address space.");
            if (b[0] == 10 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168)
                return (download, "Private address.");
            if (b[0] == 169 && b[1] == 254) return (download, "Link-local address.");
        }
        else
        {
            if (ip.IsIPv6LinkLocal) return (download, "Link-local address.");
            if ((b[0] & 254) == 252) return (download, "Unique local address.");
        }
        return (download, "IP address found. Network scope unknown.");
    }

    // AssemblyRef is evidence of a declared scope, not authentication or runtime binding.
    private static bool KnownScope(string type, string scope)
    {
        if (type == "UnityEngine.Networking.UnityWebRequest")
            return scope is "UnityEngine" or "UnityEngine.UnityWebRequestModule";
        if (scope == "netstandard") return true;
        if (type.StartsWith("System.Net.Http.", StringComparison.Ordinal)) return scope == "System.Net.Http";
        if (type.StartsWith("System.Net.Sockets.", StringComparison.Ordinal)) return scope is "System" or "System.Net.Sockets";
        return type switch
        {
            "System.Net.WebClient" => scope is "System" or "System.Net.WebClient",
            "System.Net.Dns" => scope is "System" or "System.Net.NameResolution",
            "System.Net.Mail.SmtpClient" => scope is "System" or "System.Net.Mail",
            "System.Net.WebRequest" or "System.Net.HttpWebRequest" or "System.Net.FtpWebRequest"
                => scope is "System" or "System.Net.Requests",
            "System.Diagnostics.Process" or "System.Diagnostics.ProcessStartInfo" => scope is "System" or "System.Diagnostics.Process",
            "System.Collections.Generic.IEnumerable`1" => scope == "System.Collections" || Core(),
            "System.Threading.Tasks.Task" or "System.Threading.Tasks.Task`1" => scope == "System.Threading.Tasks" || Core(),
            "System.Threading.CancellationToken" => scope == "System.Threading" || Core(),
            "System.Text.Encoding" => scope == "System.Text.Encoding" || Core(),
            "System.Security.SecureString" => scope == "System.Security.SecureString" || Core(),
            "System.Collections.Specialized.NameValueCollection" => scope is "System" or "System.Collections.Specialized",
            "System.IO.File" or "System.IO.FileInfo" or "System.IO.Directory" or "System.IO.DirectoryInfo" or
                "System.IO.FileMode" or "System.IO.FileStreamOptions" or "System.IO.FileStream"
                => scope is "System.IO.FileSystem" or "System.IO" || Core(),
            "System.IO.Stream" or "System.IO.StreamReader" or "System.IO.StreamWriter" => scope == "System.IO" || Core(),
            "System.Runtime.InteropServices.Marshal" or "System.Runtime.InteropServices.NativeLibrary"
                => scope == "System.Runtime.InteropServices" || Core(),
            _ => scope is "System.Reflection" or "System.Reflection.Extensions" || Core()
        };
        bool Core() => scope is "mscorlib" or "System.Runtime" or "System.Private.CoreLib";
    }

    // A method family is only a candidate until scope and signature checks in Operand.
    private static string Operation(string type, string name)
    {
        string sync = name.EndsWith("TaskAsync", StringComparison.Ordinal) ? name.Substring(0, name.Length - 9) :
            name.EndsWith("Async", StringComparison.Ordinal) ? name.Substring(0, name.Length - 5) : name;
        return type switch
        {
            "System.Net.WebClient" when sync is "DownloadData" or "DownloadFile" or "DownloadString" or "OpenRead"
                => "Data retrieval",
            "System.Net.WebClient" when sync is "UploadData" or "UploadFile" or "UploadString" or "UploadValues" or "OpenWrite"
                => "Data upload",
            "System.Net.Http.HttpClient" when name is "GetAsync" or "GetStringAsync" or
                "GetByteArrayAsync" or "GetStreamAsync" => "Network download",
            "System.Net.Http.HttpClient" when name is "PostAsync" or "PutAsync" or "PatchAsync" => "Network upload",
            "System.Net.Http.HttpClient" or "System.Net.Http.HttpMessageInvoker" when sync is "Send" or "Delete"
                => "Network request",
            "System.Net.WebRequest" when sync is "GetResponse" or "BeginGetResponse" => "Data retrieval",
            "System.Net.WebRequest" when sync is "GetRequestStream" or "BeginGetRequestStream" => "Data upload",
            "System.Net.HttpWebRequest" or "System.Net.FtpWebRequest"
                when sync is "GetResponse" or "BeginGetResponse" => "Network request",
            "System.Net.HttpWebRequest" or "System.Net.FtpWebRequest"
                when sync is "GetRequestStream" or "BeginGetRequestStream" => "Network request stream",
            "System.Net.Sockets.Socket" or "System.Net.Sockets.TcpClient" or "System.Net.Sockets.UdpClient"
                when sync is "Connect" or "BeginConnect" => "Network connection",
            "System.Net.Sockets.Socket" or "System.Net.Sockets.UdpClient" or "System.Net.Sockets.NetworkStream"
                when sync is "Send" or "BeginSend" or "SendTo" or "BeginSendTo" or "SendFile" or "SendPackets" or
                "Write" or "WriteByte" => "Network send",
            "System.Net.Sockets.Socket" or "System.Net.Sockets.UdpClient" or "System.Net.Sockets.NetworkStream"
                when sync is "Receive" or "BeginReceive" or "ReceiveFrom" or "BeginReceiveFrom" or
                "ReceiveMessageFrom" or "BeginReceiveMessageFrom" or "Read" or "ReadByte" => "Network receive",
            "System.Net.Dns" when sync is "GetHostEntry" or "GetHostAddresses" or "GetHostByName" or
                "GetHostByAddress" or "Resolve" => "Network name lookup",
            "System.Net.Mail.SmtpClient" when name is "Send" or "SendAsync" or "SendMailAsync" => "Network email send",
            "UnityEngine.Networking.UnityWebRequest" when name is "Send" or "SendWebRequest" => "Data request",
            "System.IO.File" or "System.IO.FileInfo" when sync is "ReadAllText" or "ReadAllBytes" or "ReadAllLines" or
                "ReadLines" or "OpenRead" or "OpenText" => "File read",
            "System.IO.File" or "System.IO.FileInfo" when sync is "WriteAllText" or "WriteAllBytes" or "WriteAllLines" or
                "AppendAllText" or "AppendAllLines" or "AppendText" or "Create" or "CreateText" or "OpenWrite" or "Replace"
                => "File write",
            "System.IO.File" or "System.IO.FileInfo" or "System.IO.Directory" or "System.IO.DirectoryInfo"
                when name == "Delete" => "File or directory deletion",
            "System.IO.File" or "System.IO.FileInfo" or "System.IO.Directory" or "System.IO.DirectoryInfo"
                when name is "Copy" or "CopyTo" or "Move" or "MoveTo" or "CreateDirectory" => "File system change",
            "System.IO.File" or "System.IO.FileInfo" when name == "Open" => "File open",
            "System.IO.FileStream" when name == ".ctor" => "File open",
            "System.IO.FileStream" when sync is "Read" or "ReadByte" or "ReadExactly" or "ReadAtLeast" => "File read",
            "System.IO.FileStream" when sync is "Write" or "WriteByte" or "SetLength" => "File write",
            "System.Diagnostics.Process" when name == "Start" => "Process start",
            "System.Reflection.Assembly" or "System.AppDomain" when name is "Load" or "LoadFrom" or "LoadFile" or
                "LoadModule" or "LoadWithPartialName" or "ReflectionOnlyLoad" or "ReflectionOnlyLoadFrom" or
                "ExecuteAssembly" or "ExecuteAssemblyByName" or "UnsafeLoadFrom" => "Dynamic code loading",
            "System.Reflection.MethodBase" or "System.Reflection.MethodInfo" or "System.Reflection.ConstructorInfo"
                or "System.Type" or "System.Delegate" or "System.Activator"
                when name is "Invoke" or "InvokeMember" or "DynamicInvoke" or "CreateInstance" => "Indirect invocation",
            "System.Runtime.InteropServices.Marshal" when name is "GetDelegateForFunctionPointer" or
                "GetFunctionPointerForDelegate" => "Native interop bridge",
            "System.Runtime.InteropServices.NativeLibrary" when name is "Load" or "TryLoad" => "Native library load",
            _ => null
        };
    }

    internal static CodeInspection Inspect(byte[] data, int start, string assembly, long[] rows, int[] widths,
        long[] offsets, int str, int blob, Dictionary<string, (long Begin, long End)> streams,
        Func<long, long, long> map, bool ilOnly, string library, long cor)
    {
        var result = new CodeInspection();
        int methods = 0, constructors = 0, instructions = 0, sites = 0, declarations = 0;
        int heapBudget = 131072, bodyBudget = 131072, branchBudget = 32768, detailBudget = 16384, issues = 0;
        var names = new Dictionary<int, string>();
        var utf8 = new UTF8Encoding(false, true);
        var utf16 = new UnicodeEncoding(false, false, true);
        var references = new Dictionary<int, (string Type, string Scope, int Rid)>();
        var imports = new Dictionary<int, (string Module, string Name, bool Exact, string Site)>();
        int verified = 0;
        var callers = new Dictionary<int, (int Method, int Offset, string Op)>();
        int referenceBudget = 131072;
        var findings = new List<(int Method, string Text, string Category, (string Category, string Scope) Source)>();
        int pending = 0, bodies = 0, unsupported = 0, operandIssues = 0, extraSections = 0;
        string[] labels = null;
        int current = 0, il = -1;

        void Issue(string reason)
        {
            result.Incomplete = true;
            if (++issues > 16) return;
            string where = current == 0 ? "" : $"MethodDef 0x06{current:X6} " + (il < 0 ? "" : $"IL_{il:X4} ");
            result.Details.Add(where + reason);
        }
        static void Check(bool ok)
        {
            if (!ok) throw new InvalidDataException();
        }
        static void Limit(bool ok)
        {
            if (!ok) throw new InvalidOperationException();
        }
        static bool DataError(Exception ex) => ex is InvalidDataException or ArgumentException or OverflowException
            or FormatException or InvalidOperationException;
        void Failure(Exception ex) => Issue(ex is InvalidOperationException ? "Inspection limit reached." : "Damaged or unresolved IL or metadata.");

        Reader Part(long at, long length) => new(data, checked(start + (int)at), checked((int)length));
        Reader Row(int table, int id)
        {
            Check(id > 0 && id <= rows[table]);
            return Part(offsets[table] + (long)(id - 1) * widths[table], widths[table]);
        }
        static int Index(Reader r, int width) => width == 4 ? checked((int)r.U32()) : r.U16();
        string Name(Reader row, bool optional = false)
        {
            int id = Index(row, str);
            if (id == 0 && optional) return "";
            Check(id > 0);
            if (names.TryGetValue(id, out string name)) return name;
            var stream = streams["#Strings"];
            long at = stream.Begin + id;
            Check(at < stream.End);
            var text = Part(at, stream.End - at);
            do
            {
                Limit(--heapBudget >= 0 && text.Position <= 256);
            } while (text.U8() != 0);
            Check(text.Position > 1);
            name = utf8.GetString(data, start + (int)at, text.Position - 1);
            names.Add(id, name);
            return name;
        }
        Reader Entry(int id, string heap, out int begin)
        {
            if (!streams.TryGetValue(heap, out var stream)) throw new InvalidDataException();
            long at = stream.Begin + id;
            Check(id > 0 && at < stream.End);
            var header = Part(at, stream.End - at);
            int length = Compressed(header);
            Check(length > 0 && length <= header.Remaining);
            Limit(length <= 4096 && (heapBudget -= length) >= 0);
            begin = checked(start + (int)(at + header.Position));
            return new Reader(data, begin, length);
        }
        Reader Blob(int id) => Entry(id, "#Blob", out _);
        static int Parameters(Reader sig, int convention)
        {
            Check((convention & 0x8F) is 0 or 5);
            if ((convention & 16) != 0) Check(Compressed(sig) > 0);
            int count = Compressed(sig);
            Check(sig.Remaining > count);
            return count;
        }
        string TypeName(Reader r)
        {
            string name = Name(r), ns = Name(r, true);
            return ns.Length == 0 ? name : ns + "." + name;
        }
        (string Type, string Scope, int Rid) Reference(int id, int depth = 0)
        {
            Limit(depth < 8);
            if (references.TryGetValue(id, out var cached)) return cached;
            var row = Row(1, id);
            int scope = Index(row, widths[1] - 2 * str);
            int rid = scope >> 2;
            string simple = Name(row), ns = Name(row, true), scopeName;
            string type = ns.Length == 0 ? simple : ns + "." + simple;
            if ((scope & 3) == 3)
            {
                var parent = Reference(scope >> 2, depth + 1);
                type = parent.Type + "+" + type;
                scopeName = parent.Scope;
                rid = parent.Rid;
            }
            else
            {
                Check((scope & 3) == 2);
                var reference = Row(35, scope >> 2);
                reference.Skip(12 + blob);
                scopeName = Name(reference);
            }
            Limit(type.Length <= 512 && (referenceBudget -= type.Length + scopeName.Length) >= 0);
            return references[id] = (type, simple.IndexOf('.') >= 0 ? "?" : scopeName, rid);
        }

        // Only decode the small signature subset needed by the supported calls.
        string SigType(Reader sig, int depth = 0)
        {
            Limit(depth < 8);
            int kind = sig.U8();
            if (kind is 0x11 or 0x12)
            {
                int id = Compressed(sig);
                Check((id & 3) == 1);
                var token = Reference(id >> 2);
                if (token.Type == "System.Uri")
                    Check(kind == 0x12 && token.Scope is "System" or "System.Runtime" or "System.Private.Uri" or "netstandard");
                if (token.Type is "System.Diagnostics.Process" or "System.Diagnostics.ProcessStartInfo" or
                    "System.Text.Encoding" or "System.Security.SecureString" or "System.IO.Stream" or "System.IO.FileStreamOptions" or
                    "System.Collections.Generic.IEnumerable`1" or "System.IO.StreamReader" or "System.IO.StreamWriter" or "System.IO.FileStream" or
                    "System.Threading.Tasks.Task" or "System.Threading.Tasks.Task`1" or "System.Reflection.Assembly" or
                    "System.Reflection.AssemblyName" or "System.Collections.Specialized.NameValueCollection" or
                    "System.Net.Http.HttpContent" or "System.Net.Http.HttpRequestMessage" or "System.Net.Http.HttpResponseMessage")
                    Check(kind == 0x12 && KnownScope(token.Type, token.Scope));
                if (token.Type is "System.Net.Http.HttpCompletionOption" or "System.Threading.CancellationToken" or "System.IO.FileMode")
                    Check(kind == 0x11 && KnownScope(token.Type, token.Scope));
                Check(token.Type.Contains(".") && !token.Type.Contains(":"));
                return token.Type;
            }
            if (kind == 0x15)
            {
                Check(sig.Peek() is 0x11 or 0x12);
                string type = SigType(sig, depth + 1);
                int n = Compressed(sig);
                Check(n is >= 1 and <= 16);
                if (type is "System.Threading.Tasks.Task`1" or "System.Collections.Generic.IEnumerable`1")
                {
                    Check(n == 1);
                    return (type == "System.Threading.Tasks.Task`1" ? "Task:" : "Enumerable:") + SigType(sig, depth + 1);
                }
                for (int i = 0; i < n; i++) SigType(sig, depth + 1);
                return type;
            }
            if (kind is 0x10 or 0x1D) return SigType(sig, depth + 1) + (kind == 0x10 ? "&" : "[]");
            if (kind is 0x13 or 0x1E) { Compressed(sig); return "generic"; }
            return kind switch
            {
                1 when depth == 0 => "void", 2 => "bool", 5 => "byte", 8 => "int", 14 => "string",
                24 => "IntPtr", 28 => "object", >= 3 and <= 13 or 25 => "number",
                _ => throw new InvalidDataException()
            };
        }

        // Check the declared calling convention and the parameters that distinguish operations.
        static bool Compatible(string type, string name, bool instance, string ret, string[] args)
        {
            int n = args.Length;
            string first = n == 0 ? null : args[0];
            bool address = first is "string" or "System.Uri";
            bool path = first == "string";
            if (name == ".ctor")
            {
                if (!instance || ret != "void") return false;
                return type switch
                {
                    "System.IO.FileStream" => n >= 2 && first is "string" or "IntPtr" or "Microsoft.Win32.SafeHandles.SafeFileHandle",
                    "System.Net.Sockets.TcpClient" or "System.Net.Sockets.UdpClient" => n == 2 && path && args[1] == "int",
                    "System.IO.StreamReader" => path && n <= 5 && (n == 1 || args[1] is "bool" or "System.Text.Encoding" or "System.IO.FileStreamOptions"),
                    "System.IO.StreamWriter" => path && n <= 4 && (n == 1 || args[1] is "bool" or "System.IO.FileStreamOptions"),
                    _ => false
                };
            }
            if (type == "System.Net.WebClient")
            {
                if (!instance || !address) return false;
                bool task = name.EndsWith("TaskAsync", StringComparison.Ordinal);
                bool events = !task && name.EndsWith("Async", StringComparison.Ordinal);
                if (events && (first != "System.Uri" || ret != "void")) return false;
                if (events && args[n - 1] == "object") n--;
                if (task || events) name = name.Substring(0, name.Length - (task ? 9 : 5));
                bool Returns(string value) => events || ret == (task ?
                    value == "void" ? "System.Threading.Tasks.Task" : "Task:" + value : value);
                return name switch
                {
                    "DownloadString" => n == 1 && Returns("string"),
                    "DownloadData" => n == 1 && Returns("byte[]"),
                    "DownloadFile" => n == 2 && args[1] == "string" && Returns("void"),
                    "OpenRead" => n == 1 && Returns("System.IO.Stream"),
                    "OpenWrite" => (n == 1 || n == 2 && args[1] == "string") && Returns("System.IO.Stream"),
                    _ => (n == 2 || n == 3 && args[1] == "string") &&
                        args[n - 1] == (name == "UploadData" ? "byte[]" : name == "UploadValues" ?
                            "System.Collections.Specialized.NameValueCollection" : "string") &&
                        Returns(name == "UploadString" ? "string" : "byte[]")
                };
            }
            if (type is "System.Net.Http.HttpClient" or "System.Net.Http.HttpMessageInvoker")
            {
                bool send = name is "Send" or "SendAsync";
                if (!instance || (send ? first != "System.Net.Http.HttpRequestMessage" : !address)) return false;
                if (args[n - 1] == "System.Threading.CancellationToken") n--;
                if (type == "System.Net.Http.HttpMessageInvoker" && (!send || n == args.Length)) return false;
                if (type == "System.Net.Http.HttpClient" && (send || name == "GetAsync") &&
                    args[n - 1] == "System.Net.Http.HttpCompletionOption") n--;
                if (name is "PostAsync" or "PutAsync" or "PatchAsync")
                    return n == 2 && args[1] == "System.Net.Http.HttpContent" && ret == "Task:System.Net.Http.HttpResponseMessage";
                return n == 1 && ret == (name switch
                {
                    "GetStringAsync" => "Task:string",
                    "GetByteArrayAsync" => "Task:byte[]",
                    "GetStreamAsync" => "Task:System.IO.Stream",
                    "Send" => "System.Net.Http.HttpResponseMessage",
                    _ => "Task:System.Net.Http.HttpResponseMessage"
                });
            }
            if (type == "System.IO.File" && path && (name.StartsWith("Read", StringComparison.Ordinal) ||
                name.StartsWith("Write", StringComparison.Ordinal) || name.StartsWith("AppendAll", StringComparison.Ordinal)))
            {
                if (name.EndsWith("Async", StringComparison.Ordinal))
                {
                    name = name.Substring(0, name.Length - 5);
                    if (args[n - 1] == "System.Threading.CancellationToken") n--;
                    if (ret == "System.Threading.Tasks.Task") ret = "void";
                    else if (ret.StartsWith("Task:", StringComparison.Ordinal)) ret = ret.Substring(5);
                    else if (name != "ReadLines") return false;
                }
                if (!name.EndsWith("Bytes", StringComparison.Ordinal) && args[n - 1] == "System.Text.Encoding") n--;
            }
            return type switch
            {
                "System.Net.WebRequest" or "System.Net.HttpWebRequest" or "System.Net.FtpWebRequest"
                    => instance && ret != "void" && (name.StartsWith("Begin", StringComparison.Ordinal) ? n == 2 : n <= 1),
                "System.Net.Dns" => !instance && first is "string" or "System.Net.IPAddress",
                "System.Net.Sockets.TcpClient" => instance && n >= 1,
                "System.Net.Sockets.Socket" => (instance || name == "ConnectAsync") && n >= 1,
                "System.Net.Sockets.UdpClient" => instance && (n >= 1 || name == "ReceiveAsync"),
                "System.Net.Mail.SmtpClient" => instance && first is "System.Net.Mail.MailMessage" or "string",
                "UnityEngine.Networking.UnityWebRequest" => instance && n == 0 && ret != "void",
                "System.Diagnostics.Process" => instance ? n == 0 && ret == "bool" :
                    ret == type && (n == 1 && first == "System.Diagnostics.ProcessStartInfo" || path &&
                        (n == 1 || n == 2 && (args[1] is "string" or "Enumerable:string") ||
                         n is 4 or 5 && args[1] == "string" && args[n - 3] == "string" &&
                         args[n - 2] == "System.Security.SecureString" && args[n - 1] == "string")),
                "System.IO.File" when name == "ReadAllText" => !instance && ret == "string" && path && n == 1,
                "System.IO.File" when name == "ReadAllBytes" => !instance && ret == "byte[]" && path && n == 1,
                "System.IO.File" when name == "ReadAllLines" => !instance && ret == "string[]" && path && n == 1,
                "System.IO.File" when name == "ReadLines" => !instance && path && n == 1 &&
                    ret is "Enumerable:string" or "System.Collections.Generic.IAsyncEnumerable`1",
                "System.IO.File" when name is "WriteAllText" or "AppendAllText" => !instance && ret == "void" &&
                    path && n == 2 && args[1] is "string" or "System.ReadOnlySpan`1" or "System.ReadOnlyMemory`1",
                "System.IO.File" when name is "WriteAllLines" or "AppendAllLines" => !instance && ret == "void" &&
                    path && n == 2 && args[1] is "string[]" or "Enumerable:string" or "System.Collections.Generic.IAsyncEnumerable`1",
                "System.IO.File" when name == "WriteAllBytes" => !instance && ret == "void" && path &&
                    n == 2 && args[1] is "byte[]" or "System.ReadOnlySpan`1" or "System.ReadOnlyMemory`1",
                "System.IO.File" when name == "Delete" => !instance && n == 1 && path && ret == "void",
                "System.IO.File" when name is "OpenRead" or "OpenWrite" => !instance && path && n == 1 && ret == "System.IO.FileStream",
                "System.IO.File" when name is "OpenText" or "CreateText" or "AppendText" => !instance && path && n == 1 &&
                    ret == (name == "OpenText" ? "System.IO.StreamReader" : "System.IO.StreamWriter"),
                "System.IO.File" when name == "Open" => !instance && path && n is >= 2 and <= 4 && ret == "System.IO.FileStream" &&
                    (args[1] == "System.IO.FileMode" || n == 2 && args[1] == "System.IO.FileStreamOptions"),
                "System.IO.File" when name == "Create" => !instance && path && n <= 4 && ret == "System.IO.FileStream" &&
                    (n == 1 || args[1] == "int"),
                "System.IO.File" when name == "Replace" => !instance && path && n is 3 or 4 && ret == "void" &&
                    args[1] == "string" && args[2] == "string",
                "System.IO.File" when name is "Copy" or "Move" => !instance && path && ret == "void" &&
                    n is 2 or 3 && args[1] == "string" && (n == 2 || args[2] == "bool"),
                "System.IO.Directory" => !instance && path && n <= 2,
                "System.IO.FileInfo" or "System.IO.DirectoryInfo" => instance && (n == 0 || first is "string" or
                    "System.IO.FileMode" or "System.IO.FileStreamOptions" or "bool" or "int"),
                "System.Reflection.Assembly" => instance == (name == "LoadModule") &&
                    first is "string" or "byte[]" or "System.Reflection.AssemblyName" &&
                    ret == (name == "LoadModule" ? "System.Reflection.Module" : "System.Reflection.Assembly"),
                "System.AppDomain" => instance && first is "string" or "byte[]" or "System.Reflection.AssemblyName",
                "System.Reflection.MethodBase" or "System.Reflection.MethodInfo" or "System.Reflection.ConstructorInfo"
                    => instance && name == "Invoke" && n is 1 or 2 or 4 or 5 && ret == "object",
                "System.Type" => instance && name == "InvokeMember" && path,
                "System.Delegate" => instance && name == "DynamicInvoke" && n == 1 && first == "object[]",
                "System.Activator" => !instance && name == "CreateInstance",
                "System.Runtime.InteropServices.Marshal" => !instance && n is 1 or 2,
                "System.Runtime.InteropServices.NativeLibrary" => !instance && path,
                "System.IO.FileStream" or "System.Net.Sockets.NetworkStream" => instance &&
                    (name == "ReadByte" ? n == 0 && ret == "int" : n > 0),
                _ => false
            };
        }

        void Operand(OpCode op, int token, (int Begin, int Length) previousString, out (int Begin, int Length) literal)
        {
            literal = default;
            int table = token >> 24, id = token & 0xFFFFFF;
            var kind = op.OperandType;
            if (kind == OperandType.InlineString)
            {
                Check(table == 0x70);
                var value = Entry(id, "#US", out int begin);
                Check((value.Length & 1) != 0 && data[begin + value.Length - 1] <= 1);
                literal = (begin, value.Length - 1);
                return;
            }
            if (kind == OperandType.InlineType || kind == OperandType.InlineTok && table is 1 or 2 or 27)
            {
                if (table == 1) Reference(id);
                else if (table == 2) { var t = Row(2, id); t.Skip(4); TypeName(t); }
                else if (table == 27) Blob(Index(Row(27, id), blob));
                else throw new InvalidDataException();
                return;
            }
            if (table == 4 && kind is OperandType.InlineField or OperandType.InlineTok)
            {
                var field = Row(4, id);
                field.Skip(2);
                Name(field);
                Check(Blob(Index(field, blob)).U8() == 6);
                return;
            }
            bool call = op.Value is 0x27 or 0x28 or 0x29 or 0x6F or 0x73;
            if (call) sites++;
            string operation = null, target = null;
            (string Category, string Scope) source = default;
            if (kind == OperandType.InlineSig)
            {
                Check(table == 17 && op.Value == 0x29);
                var signature = Blob(Index(Row(17, id), blob));
                int calling = signature.U8();
                int count = Compressed(signature);
                Check((calling & 15) <= 5 && signature.Remaining > count);
                operation = "Indirect call";
                target = "standalone signature, destination unresolved";
                Issue("Indirect call target unknown.");
            }
            else
            {
                if (table == 43)
                {
                    var spec = Row(43, id);
                    int link = Index(spec, widths[43] - blob);
                    var args = Blob(Index(spec, blob));
                    Check(args.U8() == 0x0A);
                    int arguments = Compressed(args);
                    Check(arguments > 0 && args.Remaining >= arguments);
                    table = (link & 1) == 0 ? 6 : 10;
                    id = link >> 1;
                }
                Check(table is 6 or 10);
                var member = Row(table, id);
                int parent = 0, flags = 0, impl = 0;
                if (table == 6)
                {
                    member.Skip(4);
                    impl = member.U16();
                    flags = member.U16();
                }
                else parent = Index(member, widths[10] - str - blob);
                string name = Name(member);
                var sig = Blob(Index(member, blob));
                int convention = sig.U8();
                bool field = convention == 6;
                Check(kind == OperandType.InlineTok || (kind == OperandType.InlineField) == field);
                Check(!field || token >> 24 == 10);
                Check(token >> 24 != 43 || (convention & 16) != 0);
                int parameters = field ? 0 : Parameters(sig, convention);
                Check(sig.Remaining > 0);
                if (table == 6)
                {
                    if (!call) return;
                    if ((flags & 0x2000) != 0 || (impl & 3) == 1)
                    {
                        operation = "Native code transition";
                        target = labels[id] + $" [MethodDef 0x06{id:X6}]";
                        if ((flags & 0x2000) != 0)
                        {
                            if (imports.TryGetValue(id, out var import) && import.Module != null)
                            {
                                target += import.Name == null ? " → import path withheld" : $" → {import.Module}!{import.Name}";
                                if (import.Site == null && op.Value is 0x27 or 0x28)
                                {
                                    import.Site = $" · MethodDef 0x06{current:X6} IL_{il:X4} {op.Name}";
                                    imports[id] = import;
                                }
                            }
                            else Issue("P/Invoke target unresolved.");
                        }
                    }
                    else
                    {
                        if (id != current && !callers.ContainsKey(id))
                            callers.Add(id, (current, il, op.Name));
                        return;
                    }
                }
                else
                {
                    int typeId = parent >> 3;
                    if ((parent & 7) == 4)
                    {
                        var spec = Blob(Index(Row(27, typeId), blob));
                        Check(spec.U8() == 0x15 && spec.U8() is 0x11 or 0x12);
                        int type = Compressed(spec);
                        Check((type & 3) == 1);
                        typeId = type >> 2;
                    }
                    else Check((parent & 7) == 1);
                    var owner = Reference(typeId);
                    if (!call) return;
                    operation = Operation(owner.Type, name);
                    if (operation == null && name == ".ctor" && parameters > 0)
                        operation = owner.Type switch
                        {
                            "System.IO.StreamReader" => "File read",
                            "System.IO.StreamWriter" => "File write",
                            "System.Net.Sockets.TcpClient" or "System.Net.Sockets.UdpClient"
                                when parameters == 2 => "Network connection",
                            _ => null
                        };
                    if (operation == null) return;
                    if ((parent & 7) != 1 || !KnownScope(owner.Type, owner.Scope) || parameters > 16 ||
                        convention is not (0 or 0x20 or 0x10 or 0x30) ||
                        op.Value == 0x6F && ((convention & 0x20) == 0 || name == ".ctor") ||
                        op.Value == 0x73 && name != ".ctor" ||
                        (convention & 16) != 0 && owner.Type is not ("System.Activator" or "System.Runtime.InteropServices.Marshal"))
                    {
                        Issue("Unconfirmed declaration scope or calling convention. Operation unresolved.");
                        return;
                    }
                    string ret = SigType(sig);
                    var args = new string[parameters];
                    for (int i = 0; i < parameters; i++)
                    {
                        args[i] = SigType(sig);
                        Check(args[i] != "void");
                    }
                    Check(sig.Remaining == 0);
                    // Stream and socket constructors can also wrap existing resources.
                    if (name == ".ctor" && owner.Type != "System.IO.FileStream" && parameters > 0 && args[0] != "string") return;
                    if (!Compatible(owner.Type, name, (convention & 0x20) != 0, ret, args))
                    {
                        Issue("Unconfirmed overload. Operation unresolved.");
                        return;
                    }
                    if (operation == "Indirect invocation") Issue("Actual reflected target unknown.");
                    target = $"[{owner.Scope}] {owner.Type}::{name}";
                    // Only the immediate argument of a known one-string overload can establish a source.
                    if (previousString.Length != 0 && op.Value is 0x28 or 0x6F && token >> 24 == 10 &&
                        owner.Type == "System.Net.WebClient" && name is "DownloadString" or "DownloadData" or "OpenRead" &&
                        parameters == 1 && args[0] == "string")
                    {
                        try { source = Origin(utf16.GetString(data, previousString.Begin, previousString.Length)); }
                        catch (Exception ex) when (DataError(ex)) { Failure(ex); }
                    }
                }
            }

            result.Calls++;
            if (source.Category != null) pending |= Bit(source.Category);
            else result.Operations |= Bit(operation);
            if (detailBudget < 0) return;
            string line = $" — {assembly} / {labels[current]} [0x06{current:X6}] IL_{il:X4} " +
                $"{op.Name} 0x{token:X8} → {target}. The instruction references this operation. Execution is not established.";
            if (findings.Count == 64 || line.Length + 400 > detailBudget)
            {
                detailBudget = -1;
                return;
            }
            detailBudget -= line.Length + 400;
            findings.Add((current, line, operation, source));
        }

        void Body(long rva)
        {
            int before = issues;
            int h = Part(map(rva, 1), 1).U8();
            int header = 1, size = h >> 2;
            if ((h & 3) == 3)
            {
                var fat = Part(map(rva, 12), 12);
                int flags = fat.U16();
                Check((flags >> 12) == 3 && (flags & 0x0FE4) == 0);
                if ((flags & 8) != 0)
                {
                    extraSections++;
                    Issue("Extra method sections are not inspected.");
                }
                header = 12;
                fat.Skip(2);
                size = fat.I32();
                int locals = fat.I32();
                if (locals != 0)
                {
                    Check((locals >> 24) == 17);
                    Check(Blob(Index(Row(17, locals & 0xFFFFFF), blob)).U8() == 7);
                }
            }
            else Check((h & 3) == 2);
            Check(size > 0);
            Limit(size <= 65536);
            var code = Part(map(rva, header + size) + header, size);
            var starts = new HashSet<int>();
            var targets = new List<int>();
            (int Begin, int Length) previous = default;
            int initial = findings.Count;
            OpCode op = default;
            while (code.Remaining > 0)
            {
                il = code.Position;
                Limit(instructions < 32768 && sites < 8192 && heapBudget >= 0 && bodyBudget > 0);
                starts.Add(il);
                int value = code.U8();
                if (value == 0xFE) value = 0xFE00 | code.U8();
                Check(Opcodes.TryGetValue(value, out op));
                (int Begin, int Length) literal = default;
                int token = 0;
                bool metadata = false;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineVar:
                    case OperandType.ShortInlineI: code.Skip(1); break;
                    case OperandType.InlineVar: code.Skip(2); break;
                    case OperandType.InlineI:
                    case OperandType.ShortInlineR: code.Skip(4); break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: code.Skip(8); break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.InlineBrTarget:
                        Limit(--branchBudget >= 0);
                        int delta = op.OperandType == OperandType.ShortInlineBrTarget ? unchecked((sbyte)code.U8()) : code.I32();
                        targets.Add(checked(code.Position + delta));
                        break;
                    case OperandType.InlineSwitch:
                        int count = code.Count(4);
                        Limit((branchBudget -= count) >= 0 && 4 * count + 5 <= bodyBudget);
                        int end = code.Position + 4 * count;
                        for (int j = 0; j < count; j++) targets.Add(checked(end + code.I32()));
                        break;
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                        token = code.I32();
                        metadata = true;
                        break;
                    default: throw new InvalidDataException();
                }
                Limit((bodyBudget -= code.Position - il) >= 0);
                if (metadata)
                {
                    try
                    {
                        Operand(op, token, previous, out literal);
                    }
                    catch (Exception ex) when (DataError(ex)) { operandIssues++; Failure(ex); }
                }
                previous = literal;
                instructions++;
            }
            foreach (int target in targets) Check(starts.Contains(target));
            Check(op.Value == 0x27 || op.FlowControl is FlowControl.Return or FlowControl.Branch or FlowControl.Throw);
            // Commit the narrower interpretation only for a complete straight-line body.
            if (pending != 0 && targets.Count == 0 && issues == before)
            {
                result.Operations |= pending;
                pending = 0;
                for (int i = initial; i < findings.Count; i++)
                {
                    var hit = findings[i];
                    if (hit.Source.Category != null)
                        findings[i] = (current, hit.Text, hit.Source.Category, hit.Source);
                }
            }
            methods++;
        }

        try
        {
            if (!ilOnly) Issue("Mixed or native code is outside managed IL inspection.");
            if (streams.ContainsKey("#-") || rows[5] != 0)
                Issue("Unoptimized metadata or method pointers are unsupported.");
            else if (rows[6] == 0) Issue("No IL methods in this assembly.");
            else
            {
                Limit(rows[2] <= 2048 && rows[6] <= 4096);
                Check(rows[2] > 0);
                int count = (int)rows[6];
                labels = new string[count + 1];
                int next = 1;
                string owner = null;
                // ImplMap entries are declarations only. Report a transition only at an IL call.
                if (rows[28] > 4096) Issue("Native import table limit reached.");
                else for (int i = 1; i <= rows[28]; i++)
                {
                    try
                    {
                        var import = Row(28, i);
                        int attributes = import.U16();
                        int moduleWidth = rows[26] >= 65536 ? 4 : 2;
                        int link = Index(import, widths[28] - 2 - str - moduleWidth);
                        if ((link & 1) == 0) continue;
                        int id = link >> 1;
                        Check(id > 0 && id <= count);
                        if (imports.ContainsKey(id))
                        {
                            imports[id] = default;
                            continue;
                        }
                        string name = Name(import);
                        string module = Name(Row(26, Index(import, moduleWidth)));
                        Check((attributes & 0xC888) == 0 && (attributes & 0x30) != 0x30 &&
                            (attributes & 0x3000) != 0x3000 && (attributes & 0x700) is >= 0x100 and <= 0x500);
                        int path = module.LastIndexOfAny(new[] { '/', '\\', ':' });
                        bool hidden = path >= 0 || module.IndexOfAny(new[] { '@', '?', '#' }) >= 0 ||
                            name.IndexOfAny(new[] { '/', '\\', ':', '@', '?', '#' }) >= 0;
                        foreach (char c in name) if (c is < '!' or > '~') hidden = true;
                        imports.Add(id, (module.Substring(path + 1), hidden ? null : name, (attributes & 1) != 0, null));
                    }
                    catch (Exception ex) when (DataError(ex)) { Failure(ex); }
                }
                // The MethodList index is two bytes under the MethodDef limit.
                for (int type = 1; type <= rows[2] + 1; type++)
                {
                    Reader entry = null;
                    int firstMethod = count + 1;
                    if (type <= rows[2])
                    {
                        entry = Row(2, type);
                        entry.Skip(widths[2] - 2);
                        firstMethod = entry.U16();
                        Check(firstMethod >= next && firstMethod <= count + 1 && (type > 1 || firstMethod == 1));
                    }
                    while (next < firstMethod) labels[next++] = owner;
                    if (entry == null) break;
                    try
                    {
                        var definition = Row(2, type);
                        definition.Skip(4);
                        owner = TypeName(definition);
                    }
                    catch (Exception ex) when (DataError(ex)) { Failure(ex); owner = $"TypeDef #{type}"; }
                }
                for (current = 1; current <= count; current++)
                {
                    var method = Row(6, current);
                    long rva = method.U32();
                    int impl = method.U16(), flags = method.U16();
                    if ((flags & 0x2400) != 0 && rva == 0) declarations++;
                    else if ((impl & 7) != 0 || rva == 0) unsupported++;
                    else bodies++;
                    try
                    {
                        string name = Name(method);
                        labels[current] += "::" + name;
                        if (name is ".ctor" or ".cctor") constructors++;
                    }
                    catch (Exception ex) when (DataError(ex))
                    {
                        if ((flags & 0x2000) != 0) result.ImportIssue = "Invalid P/Invoke method name.";
                        Failure(ex);
                        labels[current] += "::?";
                    }
                    try
                    {
                        var sig = Blob(Index(method, blob));
                        int convention = sig.U8();
                        Parameters(sig, convention);
                        if ((flags & 0x2000) != 0)
                        {
                            Check((flags & 0x410) == 0x10 && rva == 0 && convention == 0 &&
                                imports.TryGetValue(current, out var entry) && entry.Module != null);
                            verified++;
                        }
                    }
                    catch (Exception ex) when (DataError(ex))
                    {
                        if ((flags & 0x2000) != 0) result.ImportIssue = "Invalid P/Invoke method or missing ImplMap.";
                        Failure(ex);
                    }
                }
                for (current = 1; current <= count; current++)
                {
                    il = -1;
                    if (instructions >= 32768 || bodyBudget <= 0 || sites >= 8192 || heapBudget < 0)
                    {
                        Issue("Assembly inspection limit reached.");
                        break;
                    }
                    try
                    {
                        var method = Row(6, current);
                        long rva = method.U32();
                        int impl = method.U16(), flags = method.U16();
                        if ((flags & 0x2400) != 0)
                        {
                            if (rva == 0) continue;
                            Issue("Abstract or imported method has an unexpected RVA.");
                        }
                        if ((impl & 7) != 0 || rva == 0)
                        {
                            Issue("No readable IL body or unsupported method implementation.");
                            continue;
                        }
                        Body(rva);
                    }
                    catch (Exception ex) when (DataError(ex)) { Failure(ex); }
                    if (pending != 0)
                    {
                        result.Operations |= Bit("Data retrieval");
                        pending = 0;
                    }
                }
                if (bodies == 0 && unsupported == 0) Issue("No readable IL bodies.");
            }
        }
        catch (Exception ex) when (DataError(ex)) { Failure(ex); }

        if (verified != rows[28] || verified != imports.Count)
            result.ImportIssue = "Invalid, unsupported or incomplete P/Invoke declarations.";
        else if (verified != 0 && result.ImportIssue == null)
            result.Imports = imports;
        current = 0;
        if (detailBudget < 0) result.Details.Add("Finding detail limit reached. Counts include further matches.");
        bool pathsOmitted = false;
        for (int i = 0; i < findings.Count; i++)
        {
            var hit = findings[i];
            string reason = hit.Category switch
            {
                "Data retrieval" => ". Source unknown.",
                "Data upload" or "Data request" => ". Destination unknown.",
                "File open" => ". Access mode unresolved.",
                _ when hit.Category == hit.Source.Category => ". " + hit.Source.Scope,
                _ when hit.Category.StartsWith("Network", StringComparison.Ordinal) => ". Destination unknown.",
                _ => ""
            };
            result.Details.Add(hit.Category + reason + hit.Text);
            if (callers.TryGetValue(hit.Method, out var caller))
            {
                string path = $"Possible local path: {labels[caller.Method]} [0x06{caller.Method:X6}] " +
                    $"IL_{caller.Offset:X4} {caller.Op} → MethodDef 0x06{hit.Method:X6} above. Reachability unknown.";
                if (path.Length <= detailBudget)
                {
                    detailBudget -= path.Length;
                    result.Details.Add(path);
                }
                else pathsOmitted = true;
            }
        }
        if (pathsOmitted) result.Details.Add("Local path detail limit reached.");
        if (issues > 16) result.Details.Add($"{issues - 16} more inspection issues.");
        result.Coverage = $"IL bodies processed: {methods}/{bodies} identified IL bodies · MethodDefs: {rows[6]} · " +
            $"Constructors declared: {constructors} · Bodyless declarations: {declarations} · Unsupported: {unsupported} · " +
            $"Operand errors: {operandIssues} · Extra sections not inspected: {extraSections} · " +
            $"Instructions: {instructions} · Call or jump sites: {sites} · Matched: {result.Calls}. " +
            "Selected signatures only. Assembly references are declarations. No runtime analysis or dependency resolution.";
        result.Summary = result.Calls > 0 ? "Operations found · " + Describe(result.Operations) :
            result.Incomplete ? "" : "No matching calls found in the inspected code.";
        if (result.Incomplete)
            result.Summary = (result.Summary + "   Code inspection incomplete. Some operations could not be checked.").TrimStart();
        if (bodies == 0 && unsupported == 0 && rows[6] == declarations)
            result.Summary = "No IL bodies found. " + result.Summary;
        if (library != null)
        {
            string scope = System.Text.RegularExpressions.Regex.Match(library,
                @"\A([\w. -]{1,256})(?:, Version=\d+(?:\.\d+){3}, Culture=[\w-]+, PublicKeyToken=(?:null|[\da-fA-F]{16}))?\z").Groups[1].Value;
            if (scope is "" or "mscorlib" or "netstandard" or "System" or "UnityEngine" or "Assembly-CSharp" or "ColossalManaged" ||
                scope.StartsWith("System.", StringComparison.Ordinal) || scope.StartsWith("UnityEngine.", StringComparison.Ordinal))
                return ReadGraph();
            int width = widths[9] - 2;
            void Link(int id, Reader row, bool contract)
            {
                try
                {
                    int coded = Index(row, width);
                    if ((coded & 3) == 2)
                    {
                        var spec = Blob(Index(Row(27, coded >> 2), blob));
                        Check(spec.U8() == 0x15 && spec.U8() == 0x12);
                        coded = Compressed(spec);
                        int count = Compressed(spec);
                        Check(count is >= 1 and <= 16);
                        for (int i = 0; i < count; i++) SigType(spec, 1);
                        Check(spec.Remaining == 0);
                    }
                    if ((coded & 3) == 0)
                    {
                        Check(coded == 0 ? !contract : (coded >> 2) <= rows[2]);
                        return;
                    }
                    Check((coded & 3) == 1);
                    var target = Reference(coded >> 2);
                    if (target.Scope != scope) return;
                    var definition = Row(2, id);
                    if (id == 1 || (definition.U32() & 0x20) != 0) return;
                    string source = TypeName(definition);
                    if (++result.ApiCount <= 256)
                        (result.Api ??= new()).Add(($"{source} [0x02{id:X6}]", target.Type, contract));
                }
                catch (Exception ex) when (DataError(ex) && heapBudget >= 0 && referenceBudget >= 0)
                {
                    result.ApiIssue ??= ex is InvalidOperationException
                        ? "API inspection incomplete. A type declaration exceeded a reader limit."
                        : "API inspection incomplete. A type declaration could not be resolved.";
                }
            }
            try
            {
                Limit(rows[2] <= 2048 && rows[9] <= 4096 && heapBudget >= 0 && referenceBudget >= 0);
                for (int id = 2; id <= rows[2]; id++)
                {
                    var type = Row(2, id);
                    type.Skip(4 + 2 * str);
                    Link(id, type, false);
                }
                for (int i = 1; i <= rows[9]; i++)
                {
                    var row = Row(9, i);
                    Link(row.U16(), row, true);
                }
            }
            catch (Exception ex) when (DataError(ex))
            {
                result.ApiIssue = (result.ApiIssue + (ex is InvalidOperationException
                    ? " API inspection limit reached." : " API table read stopped.")).TrimStart();
            }
        }
        return ReadGraph();

        CodeInspection ReadGraph()
        {
            // Independent of the IL budget and of E256 presentation.
            heapBudget = referenceBudget = 131072;
            string Identity(Reader row, bool definition)
            {
                if (definition) row.Skip(4);
                string version = $"{row.U16()}.{row.U16()}.{row.U16()}.{row.U16()}";
                uint flags = row.U32();
                int key = Index(row, blob);
                string name = Name(row), culture = Name(row, true);
                Check((flags & 0xF00) == 0 && !name.Contains(",") && !culture.Contains(","));
                string token = "null";
                if (key != 0)
                {
                    var value = Entry(key, "#Blob", out int at);
                    byte[] hash;
                    if ((flags & 1) != 0)
                    {
                        using var sha = System.Security.Cryptography.SHA1.Create();
                        hash = sha.ComputeHash(data, at, value.Length);
                        Array.Reverse(hash);
                    }
                    else
                    {
                        Check(!definition && value.Length == 8);
                        hash = new byte[8];
                        Buffer.BlockCopy(data, at, hash, 0, 8);
                    }
                    token = BitConverter.ToString(hash, 0, 8).Replace("-", "").ToLowerInvariant();
                }
                else Check((flags & 1) == 0);
                return $"{name}, Version={version}, Culture={(culture == "" ? "neutral" : culture)}, PublicKeyToken={token}";
            }
            void TypeUse(int rid, string via)
            {
                var t = Reference(rid);
                Check(t.Scope != "?");
                ref var reference = ref result.Dependencies[t.Rid - 1];
                bool game = (t.Scope switch
                {
                    "ICities" =>
                        t.Type is "ICities.IUserMod" or "ICities.ILoadingExtension" or "ICities.IAssetDataExtension" or
                            "ICities.LoadingExtensionBase" or "ICities.AssetDataExtensionBase",
                    "ColossalManaged" =>
                        t.Type == "ColossalFramework.Plugins.PluginManager",
                    "Assembly-CSharp" =>
                        t.Type is "NetInfo" or "NetAI" or "NetSegment" or "NetNode" or "BuildingInfo" or "BuildingAI" or
                            "VehicleInfo" or "PropInfo" or "SimulationManager" or "PrefabInfo" or "CustomAssetMetaData",
                    _ => false
                }) && reference.Key.EndsWith(", Culture=neutral, PublicKeyToken=null", StringComparison.Ordinal);
                if (reference.Example == null || game && (result.GameApi == null || via != null))
                    reference.Example = $"{via}TypeRef #{rid} {t.Type}";
                if (game && (result.GameApi == null || via != null))
                    result.GameApi = $"{reference.Example} → {reference.Key}";
            }
            bool hintsOnly = false;
            try
            {
                result.Identity = Identity(Row(32, 1), true);
                result.Dependencies = new (string, string)[(int)rows[35]];
                for (int i = 0; i < result.Dependencies.Length; i++)
                    result.Dependencies[i].Key = Identity(Row(35, i + 1), false);
                Limit(rows[1] <= 4096 && rows[2] <= 2048 && rows[9] <= 4096);
                for (int i = 1; i <= rows[1]; i++) TypeUse(i, null);
                int typeWidth = widths[9] - 2;
                for (int i = 2; i <= rows[2]; i++)
                {
                    var definition = Row(2, i);
                    uint flags = definition.U32();
                    string simple = Name(definition), ns = Name(definition, true);
                    string type = ns.Length == 0 ? simple : ns + "." + simple;
                    if ((flags & 7) < 2 && type.EndsWith("AI", StringComparison.Ordinal))
                        result.AiTypes[type] = result.AiTypes.ContainsKey(type) || (flags & 0x20) != 0 ||
                            simple.IndexOf('.') >= 0 || type.IndexOf('+') >= 0 ? 0 : i;
                    int parent = Index(definition, typeWidth);
                    if ((parent & 3) == 1) TypeUse(parent >> 2, $"TypeDef #{i} {type} extends ");
                }
                for (int i = 1; i <= rows[9]; i++)
                {
                    var row = Row(9, i);
                    int id = row.U16(), target = Index(row, typeWidth);
                    Check(id > 1 && id <= rows[2]);
                    if ((target & 3) == 1)
                    {
                        var owner = Row(2, id);
                        if ((owner.U32() & 0x20) == 0)
                            TypeUse(target >> 2, $"TypeDef #{id} {TypeName(owner)} implements ");
                    }
                }
                Limit(rows[40] <= 1024);
                var directory = Part(cor + 24, 8);
                long rva = directory.U32(), length = directory.U32();
                long first = length == 0 ? 0 : map(rva, length);
                for (int i = 1; i <= rows[40]; i++)
                {
                    var row = Row(40, i);
                    long offset = row.U32();
                    row.Skip(4);
                    string name = Name(row);
                    if (Index(row, row.Remaining) != 0) continue;
                    Check(offset + 4 <= length);
                    int size = Part(first + offset, 4).I32();
                    Check(size >= 0 && offset + 4 + size <= length);
                    int at = checked(start + (int)(first + offset + 4));
                    if (size >= 64 && data[at] == 'M' && data[at + 1] == 'Z')
                        result.Embedded.Add(at, (size, name));
                }
                hintsOnly = true;
                Limit(rows[26] <= 512);
                for (int i = 1; i <= rows[26]; i++)
                {
                    string module = Name(Row(26, i));
                    if (module.IndexOfAny(new[] { '/', '\\', ':' }) < 0) result.Hints.Add("ModuleRef " + module);
                }
                if (streams.TryGetValue("#US", out var us))
                {
                    Limit(us.End - us.Begin <= 262144);
                    var strings = Part(us.Begin, us.End - us.Begin);
                    while (strings.Remaining != 0)
                    {
                        int n = Compressed(strings);
                        int at = strings.Skip(n);
                        if (n is < 11 or > 513 || (n & 1) == 0) continue;
                        string value = utf16.GetString(data, start + (int)us.Begin + at, n - 1);
                        if (value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                            value.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                        {
                            Limit(result.Hints.Count < 1024);
                            result.Hints.Add("#US " + value);
                        }
                    }
                }
            }
            catch (Exception ex) when (DataError(ex) || ex is System.Security.Cryptography.CryptographicException)
            {
                if (hintsOnly) result.HintIssue = "ModuleRef or #US hints incomplete.";
                else result.GraphIssue = ex is InvalidOperationException ? "Dependency reader limit." : "Incomplete dependency metadata.";
            }
            return result;
        }
    }
}
