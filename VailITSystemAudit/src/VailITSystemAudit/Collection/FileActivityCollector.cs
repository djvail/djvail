using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;
using Microsoft.Extensions.Logging;
using VailITSystemAudit.Configuration;
using VailITSystemAudit.Filtering;
using VailITSystemAudit.Model;
using VailITSystemAudit.Processing;

namespace VailITSystemAudit.Collection;

/// <summary>
/// Listens to the Windows kernel's file events through ETW (Event Tracing for Windows): the same
/// low-overhead mechanism Windows' own performance tools use. Every event carries the process ID, which
/// is turned into a process name and user account by <see cref="ProcessInfoCache"/>.
///
///   Create (new file, or replaced)  → Created     Write  → Modified (one per burst, see WriteCoalescer)
///   Delete / delete-on-close         → Deleted     Rename → Renamed (old name)
///
/// Filtering happens right here on the event thread, before anything is queued, so ignored folders
/// cost almost nothing.
/// </summary>
public sealed class FileActivityCollector : IDisposable
{
    // NtCreateFile dispositions and options (wdm.h)
    private const int FILE_SUPERSEDE = 0, FILE_CREATE = 2, FILE_OVERWRITE = 4, FILE_OVERWRITE_IF = 5;
    private const int FILE_DIRECTORY_FILE = 0x1, FILE_DELETE_ON_CLOSE = 0x1000;

    private readonly FileMonitoringOptions _options;
    private readonly ExclusionProvider _exclusions;
    private readonly ProcessInfoCache _processes;
    private readonly AuditPipeline _pipeline;
    private readonly ILogger _log;
    private readonly WriteCoalescer _coalescer;
    private readonly int _ownPid = Environment.ProcessId;
    private readonly bool _ignoreSystemProcess;
    private TraceEventSession? _session;

    public FileActivityCollector(FileMonitoringOptions options, ExclusionProvider exclusions, ProcessInfoCache processes,
                                 AuditPipeline pipeline, ILogger log, bool ignoreSystemProcess = false)
    {
        // With share auditing on, the System process's actions are mostly SMB clients' changes, which
        // event 5145 records with the real remote user, so they would only be duplicates here.
        _ignoreSystemProcess = ignoreSystemProcess;
        _options = options;
        _exclusions = exclusions;
        _processes = processes;
        _pipeline = pipeline;
        _log = log;
        _coalescer = new WriteCoalescer(TimeSpan.FromSeconds(options.WriteCoalesceSeconds));
    }

    public void UpdateOptions(FileMonitoringOptions o) => _coalescer.Gap = TimeSpan.FromSeconds(o.WriteCoalesceSeconds);

    /// <summary>Runs until <see cref="Stop"/> is called (blocks the calling thread).</summary>
    public void Run()
    {
        if (TraceEventSession.IsElevated() != true)
            throw new UnauthorizedAccessException("File monitoring needs administrator rights (run the service as LocalSystem).");

        _session = new TraceEventSession(_options.SessionName, TraceEventSessionOptions.Create)
        {
            BufferSizeMB = Math.Clamp(_options.EtwBufferSizeMB, 1, 256),
            StopOnDispose = true,
        };
        _session.EnableKernelProvider(
            KernelTraceEventParser.Keywords.Process |
            KernelTraceEventParser.Keywords.DiskFileIO |    // file object → file name mapping
            KernelTraceEventParser.Keywords.FileIOInit);    // create / write / delete / rename requests

        var k = _session.Source.Kernel;
        k.ProcessStart += p => _processes.OnStart(p.ProcessID, p.ImageFileName);
        k.ProcessDCStart += p => _processes.OnStart(p.ProcessID, p.ImageFileName);   // already running when we started
        k.ProcessStop += p => _processes.OnStop(p.ProcessID);
        k.FileIOCreate += OnCreate;
        k.FileIOWrite += OnWrite;
        k.FileIODelete += d => Record(d, d.FileName, FileAction.Deleted);
        k.FileIORename += d => Record(d, d.FileName, FileAction.Renamed);

        _log.LogInformation("File monitoring started (ETW session '{Session}').", _options.SessionName);
        _session.Source.Process();   // returns when the session is stopped
    }

    public void Stop()
    {
        try { _session?.Stop(); } catch (Exception ex) { _log.LogDebug(ex, "Stopping ETW session"); }
    }

    public void Dispose()
    {
        _session?.Dispose();
        _session = null;
    }

    private void OnCreate(FileIOCreateTraceData d)
    {
        int options = (int)d.CreateOptions;
        int disposition = (int)d.CreateDisposition;
        bool isDirectory = (options & FILE_DIRECTORY_FILE) != 0;
        if (isDirectory && !_options.TrackDirectories) return;

        FileAction action;
        if ((options & FILE_DELETE_ON_CLOSE) != 0) action = FileAction.Deleted;
        else if (disposition is FILE_CREATE or FILE_SUPERSEDE or FILE_OVERWRITE_IF) action = FileAction.Created;
        else if (disposition == FILE_OVERWRITE && !isDirectory) action = FileAction.Modified;
        else return;   // plain open: reads and later writes are handled separately

        Record(d, d.FileName, action);
    }

    private void OnWrite(FileIOReadWriteTraceData d)
    {
        int pid = d.ProcessID;
        if (pid == 4 && _options.IgnoreSystemProcessWrites) return;
        string path = d.FileName;
        if (string.IsNullOrEmpty(path) || _exclusions.Current.IsExcludedPath(path)) return;
        if (!_coalescer.ShouldRecord(pid, path, d.TimeStamp)) return;
        Record(d, path, FileAction.Modified, alreadyFiltered: true);
    }

    private void Record(TraceEvent d, string path, FileAction action, bool alreadyFiltered = false)
    {
        int pid = d.ProcessID;
        if (pid == _ownPid || pid < 0 || (pid == 4 && _ignoreSystemProcess)) return;
        var exclusions = _exclusions.Current;
        if (!alreadyFiltered && (string.IsNullOrEmpty(path) || exclusions.IsExcludedPath(path))) return;

        var proc = _processes.Get(pid);
        if (exclusions.IsExcludedProcess(proc.Name)) return;

        if (action is FileAction.Deleted or FileAction.Renamed) _coalescer.Forget(pid, path);
        _pipeline.PostFile(new FileActivity(d.TimeStamp, action, path, proc.Name, proc.Path, pid, proc.User));
        _processes.Cleanup();
    }
}
