using TinyPinyin;

namespace AEAssist4.DutyFlow;

/// <summary>名称直接检索；首次输入拼音时分帧建立索引，避免一次转写整张装备表。</summary>
internal sealed class DutyItemSearch<T>(Func<T, string> nameOf)
{
    private IReadOnlyList<T>? _catalog;
    private (string Full, string Initials)[]? _keys;
    private int _indexed;
    private string? _lastQuery;
    private readonly List<T> _results = [];

    public IReadOnlyList<T> Results => _results;

    public bool Update(IReadOnlyList<T> catalog, string query)
    {
        if (!ReferenceEquals(_catalog, catalog))
        {
            _catalog = catalog;
            _keys = null;
            _indexed = 0;
            _lastQuery = null;
        }
        if (_lastQuery == query) return true;
        _results.Clear();
        var text = query.Trim();
        if (text.Length == 0)
        {
            _lastQuery = query;
            return true;
        }

        var latin = text.AsSpan().IndexOfAnyInRange('a', 'z') >= 0 ||
                    text.AsSpan().IndexOfAnyInRange('A', 'Z') >= 0;
        if (latin)
        {
            _keys ??= new (string, string)[catalog.Count];
            var end = Math.Min(_indexed + 1024, catalog.Count);
            for (; _indexed < end; _indexed++)
            {
                var name = nameOf(catalog[_indexed]);
                _keys[_indexed] = (PinyinHelper.GetPinyin(name, ""), PinyinHelper.GetPinyinInitials(name));
            }
            if (_indexed < catalog.Count)
            {
                _lastQuery = null;
                return false;
            }
        }

        var phonetic = latin ? text.Replace(" ", "").Replace("'", "") : "";
        for (var i = 0; i < catalog.Count; i++)
        {
            var item = catalog[i];
            if (nameOf(item).Contains(text, StringComparison.OrdinalIgnoreCase) ||
                latin && (_keys![i].Full.Contains(phonetic, StringComparison.OrdinalIgnoreCase) ||
                          _keys[i].Initials.Contains(phonetic, StringComparison.OrdinalIgnoreCase)))
                _results.Add(item);
        }
        _lastQuery = query;
        return true;
    }
}
