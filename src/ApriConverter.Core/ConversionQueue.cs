using ApriConverter.Core.Models;

namespace ApriConverter.Core;

public sealed class ConversionQueue
{
    private readonly List<ConversionJob> _jobs = new();

    public IReadOnlyList<ConversionJob> Jobs => _jobs.AsReadOnly();

    public void Add(ConversionJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        _jobs.Add(job);
    }

    public bool Remove(Guid jobId)
    {
        var job = _jobs.FirstOrDefault(j => j.Id == jobId);
        if (job is null || job.Status == JobStatus.Running)
            return false;
        return _jobs.Remove(job);
    }

    public bool MoveUp(Guid jobId)
    {
        var index = _jobs.FindIndex(j => j.Id == jobId);
        if (index <= 0) return false;
        (_jobs[index - 1], _jobs[index]) = (_jobs[index], _jobs[index - 1]);
        return true;
    }

    public bool MoveDown(Guid jobId)
    {
        var index = _jobs.FindIndex(j => j.Id == jobId);
        if (index < 0 || index >= _jobs.Count - 1) return false;
        (_jobs[index + 1], _jobs[index]) = (_jobs[index], _jobs[index + 1]);
        return true;
    }

    public void Cancel(Guid jobId)
    {
        var job = _jobs.FirstOrDefault(j => j.Id == jobId);
        if (job is null) return;
        if (job.Status is JobStatus.Queued or JobStatus.Running or JobStatus.Paused)
            job.Status = JobStatus.Cancelled;
    }

    public ConversionJob? GetNextQueued() => _jobs.FirstOrDefault(j => j.Status == JobStatus.Queued);

    public bool IsAnyRunning() => _jobs.Any(j => j.Status == JobStatus.Running);
}
