using Hitbench.Resources.DataModels;
using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace Hitbench.Services;

internal sealed class OHsExportSearchRun(CancellationToken caller, IProgress<OHsExportProgress>? progress) : IDisposable
{
    private readonly CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(caller);
    private readonly object reportGate = new();
    private long lastReport = Stopwatch.GetTimestamp();
    private int? bestFiles;
    private ExceptionDispatchInfo? failure;

    internal CancellationToken Token => stop.Token;

    internal void Check()
    {
        caller.ThrowIfCancellationRequested();
        stop.Token.ThrowIfCancellationRequested();
        if (progress is not null && ReportDue()) Report(heartbeat: true);
    }

    private bool ReportDue() => Stopwatch.GetElapsedTime(Volatile.Read(ref lastReport)).TotalMilliseconds >= 250;

    internal void Improve(int files) => Report(files);

    internal void Report(int? files = null, bool heartbeat = false)
    {
        if (progress is null) return;
        lock (reportGate)
        {
            caller.ThrowIfCancellationRequested();
            stop.Token.ThrowIfCancellationRequested();
            if (heartbeat && !ReportDue()) return;
            if (files is int count)
            {
                if (bestFiles is int current && current <= count) return;
                bestFiles = count;
            }
            Volatile.Write(ref lastReport, Stopwatch.GetTimestamp());
            try
            {
                progress.Report(new(35, bestFiles is int best ? $"Optimizing sample reuse ({best} files)" : "Optimizing sample reuse"));
            }
            catch (Exception error)
            {
                Fail(error);
                throw;
            }
            caller.ThrowIfCancellationRequested();
        }
    }

    internal void RunWorkers(int count, Action work)
    {
        var tasks = new Task[count - 1];
        for (var i = 0; i < tasks.Length; i++) tasks[i] = Task.Run(Work);
        Work();
        Task.WhenAll(tasks).GetAwaiter().GetResult();
        failure?.Throw();
        caller.ThrowIfCancellationRequested();

        void Work()
        {
            try { work(); }
            catch (OperationCanceledException error) when (
                (error.CancellationToken == caller || error.CancellationToken == stop.Token) && stop.IsCancellationRequested)
            {
                // Another worker failed, or the caller cancelled the attempt.
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }
    }

    private void Fail(Exception error)
    {
        if (Interlocked.CompareExchange(ref failure, ExceptionDispatchInfo.Capture(error), null) is null)
            stop.Cancel();
    }

    public void Dispose() => stop.Dispose();
}
