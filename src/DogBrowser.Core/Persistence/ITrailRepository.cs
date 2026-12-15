using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Persistence;

/// <summary>Where the tree is saved. Every change is written immediately.</summary>
public interface ITrailRepository
{
    IReadOnlyList<TrailNode> LoadAll();
    void Upsert(IEnumerable<TrailNode> nodes);
    void Delete(IEnumerable<long> ids);
}

/// <summary>A repository that keeps nothing. For tests and private windows.</summary>
public sealed class InMemoryTrailRepository : ITrailRepository
{
    private readonly Dictionary<long, TrailNode> _rows = new();

    public int WriteCount { get; private set; }

    public IReadOnlyList<TrailNode> LoadAll() => _rows.Values.Select(n => n.Clone()).ToList();

    public void Upsert(IEnumerable<TrailNode> nodes)
    {
        foreach (var n in nodes)
        {
            _rows[n.Id] = n.Clone();
            WriteCount++;
        }
    }

    public void Delete(IEnumerable<long> ids)
    {
        foreach (var id in ids)
            _rows.Remove(id);
    }
}
