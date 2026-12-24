using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Models.Pcb;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>Altium's PCB layer names, as rule scopes such as <c>OnLayer('Top Layer')</c> name layers.</summary>
public static class PcbLayerNames
{
    /// <summary>
    /// The name Altium gives a layer id: <c>Top Layer</c> (1), <c>Mid-Layer 1</c> (2) to <c>Mid-Layer 30</c> (31),
    /// <c>Bottom Layer</c> (32), the overlays, pastes and solders (33 to 38), <c>Internal Plane 1</c> to 16 (39 to 54),
    /// <c>Keep-Out Layer</c> (56), <c>Mechanical 1</c> to 16 (57 to 72) and <c>Multi-Layer</c> (74).
    /// </summary>
    /// <param name="layer">The layer id.</param>
    /// <returns>The name, or <c>Layer n</c> for an id Altium does not name.</returns>
    public static string Of(int layer) => layer switch
    {
        1 => "Top Layer",
        >= 2 and <= 31 => $"Mid-Layer {layer - 1}",
        32 => "Bottom Layer",
        33 => "Top Overlay",
        34 => "Bottom Overlay",
        35 => "Top Paste",
        36 => "Bottom Paste",
        37 => "Top Solder",
        38 => "Bottom Solder",
        >= 39 and <= 54 => $"Internal Plane {layer - 38}",
        55 => "Drill Guide",
        56 => "Keep-Out Layer",
        >= 57 and <= 72 => $"Mechanical {layer - 56}",
        73 => "Drill Drawing",
        74 => "Multi-Layer",
        _ => $"Layer {layer}",
    };

    // The forms a scope may name a layer by, folded: "Top Layer", "TopLayer", "TOP", "Mid-Layer 1", "MID1",
    // "Internal Plane 2", "PLANE2", "Mechanical 3", "MECHANICAL3", "M3".
    internal static IEnumerable<string> Aliases(int layer)
    {
        yield return Fold(Of(layer));
        switch (layer)
        {
            case 1: yield return "top"; break;
            case 32: yield return "bottom"; break;
            case >= 2 and <= 31: yield return $"mid{layer - 1}"; break;
            case >= 39 and <= 54: yield return $"plane{layer - 38}"; break;
            case >= 57 and <= 72: yield return $"m{layer - 56}"; break;
            case 74: yield return "multilayer"; break;
            case 56: yield return "keepout"; break;
        }
    }

    internal static string Fold(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }
}

// What a scope is tested against: one primitive, with what it belongs to.
internal sealed record PcbScopeSubject
{
    public required string Kind { get; init; }             // Track, Arc, Via, Pad, Fill, Region, Polygon, Text, Component
    public string? Net { get; init; }
    public int Layer { get; init; }
    public int[] Layers { get; init; } = [];              // every layer it has copper (or shape) on
    public PcbComponent? Component { get; init; }
    public PcbPolygon? Polygon { get; init; }              // the pour it is part of, or itself
    public PcbPad? Pad { get; init; }
    public bool IsKeepout { get; init; }
}

// A rule scope (Altium's query language, the part design rules use): All, InNet, InNetClass, InComponent,
// InComponentClass, HasFootprint, InDifferentialPair(Class), InAnyDifferentialPair, InxSignal(Class), InPadClass,
// OnLayer, ExistsOnLayer, OnOutside, IsTrack and the other object kinds, InPoly, InPolygon/InNamedPolygon, IsKeepOut,
// InAnyComponent, joined by AND, OR, NOT and parentheses. Anything else is unknown: a scope using it matches nothing, and says why.
internal abstract class PcbScope
{
    private static readonly ConcurrentDictionary<string, PcbScope> Cache = new(StringComparer.Ordinal);

    public static PcbScope Parse(string expression) => Cache.GetOrAdd(expression ?? "", e => new Parser(e).ParseAll());

    // True or false, or null when the scope uses a term this library does not know.
    public abstract bool? Matches(PcbScopeSubject subject, PcbRuleIndex index);

    // The first term this library does not know, if any.
    public abstract string? Unsupported { get; }

    // The scope in the format-neutral form.
    public abstract PcbRuleScope ToShared(PcbRuleIndex index);

    // Whether the text is a query, though it may use terms this library does not evaluate.
    public virtual bool IsQuery => true;

    // The format-neutral scope as Altium's query, or a NotSupportedException when there is none.
    public static string QueryOf(PcbRuleScope scope, PcbRuleIndex index)
    {
        // Every part of a joined scope that is itself joined goes in brackets.
        string Part(PcbRuleScope s) => s is PcbRuleScope.And or PcbRuleScope.Or or PcbRuleScope.Not ? $"({QueryOf(s, index)})" : QueryOf(s, index);
        switch (scope)
        {
            case PcbRuleScope.All: return "All";
            case PcbRuleScope.Not n: return "Not " + Part(n.Inner);
            case PcbRuleScope.And a: return $"{Part(a.Left)} And {Part(a.Right)}";
            case PcbRuleScope.Or o: return $"{Part(o.Left)} Or {Part(o.Right)}";
            case PcbRuleScope.Unknown u:
                return Parse(u.Text).IsQuery ? u.Text : throw new NotSupportedException($"The scope '{u.Text}' is not an Altium query.");
            case PcbRuleScope.Test { Kind: PcbScopeTest.Layer or PcbScopeTest.ExistsOnLayer } t:
            {
                // By the name the layer has here; another format's name for it is replaced by Altium's.
                var word = t.Kind == PcbScopeTest.Layer ? "OnLayer" : "ExistsOnLayer";
                if (t.Name is { } name && index.LayersNamed(name).Length > 0) return Call(word, name);
                if (t.Layers.Count == 0) throw new NotSupportedException($"The board has no layer '{t.Name}'.");
                var each = string.Join(" Or ", t.Layers.Select(l => Call(word, PcbLayerNames.Of(l))));
                return t.Layers.Count == 1 ? each : $"({each})";
            }
            case PcbRuleScope.Test { Kind: PcbScopeTest.Zone } t: return t.Name is null ? "InPoly" : Call("InNamedPolygon", t.Name);
            case PcbRuleScope.Test t:
                return t.Kind switch
                {
                    PcbScopeTest.Net => Call("InNet", t.Name),
                    PcbScopeTest.NetClass => Call("InNetClass", t.Name),
                    PcbScopeTest.DifferentialPair => t.Name is null ? "InAnyDifferentialPair" : Call("InDifferentialPair", t.Name),
                    PcbScopeTest.DifferentialPairClass => Call("InDifferentialPairClass", t.Name),
                    PcbScopeTest.SignalPath => Call("InxSignal", t.Name),
                    PcbScopeTest.SignalPathClass => Call("InxSignalClass", t.Name),
                    PcbScopeTest.Component => Call("InComponent", t.Name),
                    PcbScopeTest.ComponentClass => Call("InComponentClass", t.Name),
                    PcbScopeTest.Footprint => Call("HasFootprint", t.Name),
                    PcbScopeTest.PadClass => Call("InPadClass", t.Name),
                    PcbScopeTest.AnyComponent => "InAnyComponent",
                    PcbScopeTest.Track => "IsTrack",
                    PcbScopeTest.Arc => "IsArc",
                    PcbScopeTest.Via => "IsVia",
                    PcbScopeTest.Pad => "IsPad",
                    PcbScopeTest.SmdPad => "IsSMTPin",
                    PcbScopeTest.ThroughHolePad => "IsThruPin",
                    PcbScopeTest.Fill => "IsFill",
                    PcbScopeTest.Region => "IsRegion",
                    PcbScopeTest.Text => "IsText",
                    PcbScopeTest.IsComponent => "IsComponent",
                    PcbScopeTest.Keepout => "IsKeepOut",
                    _ => throw new NotSupportedException($"Altium has no test for {t.Kind}."),
                };
            default: throw new NotSupportedException($"Altium has no scope like {scope}.");
        }

        // A query's text is between single quotes, with no way to have one inside; a bar would end the rule's field.
        static string Call(string word, string? name) =>
            string.IsNullOrEmpty(name) ? throw new NotSupportedException($"{word} needs a name.")
            : name.AsSpan().ContainsAny('\'', '|') ? throw new NotSupportedException($"Altium cannot name {name} in a rule.")
            : $"{word}('{name}')";
    }

    private sealed class Const(bool value) : PcbScope
    {
        public override bool? Matches(PcbScopeSubject s, PcbRuleIndex i) => value;
        public override string? Unsupported => null;
        public override PcbRuleScope ToShared(PcbRuleIndex i) => value ? new PcbRuleScope.All() : new PcbRuleScope.Not(new PcbRuleScope.All());
    }

    private sealed class Unknown(string term, string text, bool isQuery) : PcbScope
    {
        public override bool IsQuery => isQuery;
        public override bool? Matches(PcbScopeSubject s, PcbRuleIndex i) => null;
        public override string? Unsupported => term;
        public override PcbRuleScope ToShared(PcbRuleIndex i) => new PcbRuleScope.Unknown(text);
    }

    private sealed class Not(PcbScope inner) : PcbScope
    {
        public override bool? Matches(PcbScopeSubject s, PcbRuleIndex i) => inner.Matches(s, i) is { } v ? !v : null;
        public override string? Unsupported => inner.Unsupported;
        public override PcbRuleScope ToShared(PcbRuleIndex i) => new PcbRuleScope.Not(inner.ToShared(i));
    }

    private sealed class And(PcbScope left, PcbScope right) : PcbScope
    {
        public override bool? Matches(PcbScopeSubject s, PcbRuleIndex i)
        {
            var l = left.Matches(s, i);
            if (l == false) return false;
            var r = right.Matches(s, i);
            return r == false ? false : l is null || r is null ? null : true;
        }
        public override string? Unsupported => left.Unsupported ?? right.Unsupported;
        public override PcbRuleScope ToShared(PcbRuleIndex i) => new PcbRuleScope.And(left.ToShared(i), right.ToShared(i));
    }

    private sealed class Or(PcbScope left, PcbScope right) : PcbScope
    {
        public override bool? Matches(PcbScopeSubject s, PcbRuleIndex i)
        {
            var l = left.Matches(s, i);
            if (l == true) return true;
            var r = right.Matches(s, i);
            return r == true ? true : l is null || r is null ? null : false;
        }
        public override string? Unsupported => left.Unsupported ?? right.Unsupported;
        public override PcbRuleScope ToShared(PcbRuleIndex i) => new PcbRuleScope.Or(left.ToShared(i), right.ToShared(i));
    }

    private sealed class Term(string name, string? argument) : PcbScope
    {
        private static bool Is(string? a, string? b) => a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        public override string? Unsupported => null;

        public override bool? Matches(PcbScopeSubject s, PcbRuleIndex i) => name switch
        {
            "all" => true,
            "innet" => Is(s.Net, argument),
            "innetclass" => s.Net is not null && i.InClass(PcbRuleIndex.NetClass, argument!, s.Net),
            "indifferentialpair" => s.Net is not null && i.PairOf(s.Net) is { } pair && Is(pair, argument),
            "indifferentialpairclass" => s.Net is not null && i.PairOf(s.Net) is { } pair && i.InClass(PcbRuleIndex.PairClass, argument!, pair),
            "inanydifferentialpair" => s.Net is not null && i.PairOf(s.Net) is not null,
            "inxsignal" => s.Net is not null && i.InSignal(argument!, s.Net),
            "inxsignalclass" => s.Net is not null && i.InSignalClass(argument!, s.Net),
            "onoutside" => s.Layer is 1 or 32,
            "incomponent" => Is(s.Component?.Designator, argument),
            "incomponentclass" => s.Component?.Designator is { } d && i.InClass(PcbRuleIndex.ComponentClass, argument!, d),
            "hasfootprint" => Is(s.Component?.Pattern, argument),
            "inanycomponent" => s.Component is not null,
            "inpadclass" => s.Pad is { } pad && i.InClass(PcbRuleIndex.PadClass, argument!, $"{s.Component?.Designator}-{pad.Designator}"),
            "onlayer" => i.LayerNamed(argument!, s.Layer),
            "existsonlayer" => s.Layers.Any(l => i.LayerNamed(argument!, l)),
            "inpoly" or "inpolygon" when argument is null => s.Polygon is not null,
            "inpolygon" or "innamedpolygon" => Is(s.Polygon?.Name, argument),
            "iskeepout" => s.IsKeepout,
            "istrack" => s.Kind == "Track",
            "isarc" => s.Kind == "Arc",
            "isvia" => s.Kind == "Via",
            "ispad" => s.Kind == "Pad",
            "isfill" => s.Kind == "Fill",
            "isregion" => s.Kind == "Region",
            "ispolygon" or "ispoly" => s.Kind == "Polygon",
            "istext" => s.Kind == "Text",
            "iscomponent" => s.Kind == "Component",
            "issmtpin" or "issmdpad" => s.Kind == "Pad" && s.Pad is { } sp && sp.HoleSize.ToRaw() == 0,
            "isthrupin" or "isthrupad" or "isthruholepad" => s.Kind == "Pad" && s.Pad is { } p && p.HoleSize.ToRaw() > 0,
            _ => null,
        };

        public override PcbRuleScope ToShared(PcbRuleIndex i)
        {
            if (name == "all") return new PcbRuleScope.All();
            if (name == "onoutside")
                return new PcbRuleScope.Or(new PcbRuleScope.Test(PcbScopeTest.Layer, PcbLayerNames.Of(1)) { Layers = [1] }, new PcbRuleScope.Test(PcbScopeTest.Layer, PcbLayerNames.Of(32)) { Layers = [32] });
            PcbScopeTest? test = name switch
            {
                "innet" => PcbScopeTest.Net,
                "innetclass" => PcbScopeTest.NetClass,
                "indifferentialpair" or "inanydifferentialpair" => PcbScopeTest.DifferentialPair,
                "inxsignal" => PcbScopeTest.SignalPath,
                "inxsignalclass" => PcbScopeTest.SignalPathClass,
                "indifferentialpairclass" => PcbScopeTest.DifferentialPairClass,
                "incomponent" => PcbScopeTest.Component,
                "incomponentclass" => PcbScopeTest.ComponentClass,
                "hasfootprint" => PcbScopeTest.Footprint,
                "inanycomponent" => PcbScopeTest.AnyComponent,
                "inpadclass" => PcbScopeTest.PadClass,
                "onlayer" => PcbScopeTest.Layer,
                "existsonlayer" => PcbScopeTest.ExistsOnLayer,
                "inpoly" or "inpolygon" or "innamedpolygon" or "ispolygon" or "ispoly" => PcbScopeTest.Zone,
                "iskeepout" => PcbScopeTest.Keepout,
                "istrack" => PcbScopeTest.Track,
                "isarc" => PcbScopeTest.Arc,
                "isvia" => PcbScopeTest.Via,
                "ispad" => PcbScopeTest.Pad,
                "issmtpin" or "issmdpad" => PcbScopeTest.SmdPad,
                "isthrupin" or "isthrupad" or "isthruholepad" => PcbScopeTest.ThroughHolePad,
                "isfill" => PcbScopeTest.Fill,
                "isregion" => PcbScopeTest.Region,
                "istext" => PcbScopeTest.Text,
                "iscomponent" => PcbScopeTest.IsComponent,
                _ => null,
            };
            if (test is not { } kind) return new PcbRuleScope.Unknown(argument is null ? name : $"{name}('{argument}')");
            return new PcbRuleScope.Test(kind, argument)
            {
                Layers = kind is PcbScopeTest.Layer or PcbScopeTest.ExistsOnLayer ? i.LayersNamed(argument!) : [],
            };
        }

        public static readonly HashSet<string> Known = new(StringComparer.Ordinal)
        {
            "all", "innet", "innetclass", "indifferentialpair", "indifferentialpairclass", "incomponent", "incomponentclass",
            "hasfootprint", "inanycomponent", "inpadclass", "onlayer", "existsonlayer", "inpoly", "inpolygon", "innamedpolygon",
            "iskeepout", "istrack", "isarc", "isvia", "ispad", "isfill", "isregion", "ispolygon", "ispoly", "istext", "iscomponent",
            "issmtpin", "isthrupin", "issmdpad", "isthrupad", "isthruholepad", "inanydifferentialpair", "inxsignal", "inxsignalclass", "onoutside",
        };
        public static readonly HashSet<string> NeedsArgument = new(StringComparer.Ordinal)
        {
            "innet", "innetclass", "indifferentialpair", "indifferentialpairclass", "incomponent", "incomponentclass",
            "hasfootprint", "inpadclass", "onlayer", "existsonlayer", "innamedpolygon", "inxsignal", "inxsignalclass",
        };
    }

    private sealed class Parser(string text)
    {
        private int _pos;

        public PcbScope ParseAll()
        {
            if (string.IsNullOrWhiteSpace(text)) return new Const(true);
            try
            {
                var scope = ParseOr();
                SkipSpace();
                return _pos == text.Length ? scope : new Unknown(text, text, false);
            }
            catch (FormatException)
            {
                return new Unknown(text, text, false);
            }
        }

        private PcbScope ParseOr()
        {
            var left = ParseAnd();
            while (Keyword("or") || Symbol("||")) left = new Or(left, ParseAnd());
            return left;
        }

        private PcbScope ParseAnd()
        {
            var left = ParseNot();
            while (Keyword("and") || Symbol("&&")) left = new And(left, ParseNot());
            return left;
        }

        private PcbScope ParseNot() => Keyword("not") || Symbol("!") ? new Not(ParseNot()) : ParsePrimary();

        private PcbScope ParsePrimary()
        {
            SkipSpace();
            if (Symbol("("))
            {
                var inner = ParseOr();
                if (!Symbol(")")) throw new FormatException();
                return inner;
            }
            var start = _pos;
            while (_pos < text.Length && (char.IsLetterOrDigit(text[_pos]) || text[_pos] == '_')) _pos++;
            if (_pos == start) throw new FormatException();
            var word = text[start.._pos];
            var name = word.ToLowerInvariant();
            string? argument = null;
            if (Symbol("("))
            {
                SkipSpace();
                if (!Symbol(")"))
                {
                    argument = ReadLiteral();
                    while (Symbol(",")) ReadLiteral();   // extra arguments (a layer to a net class, say) are not used
                    if (!Symbol(")")) throw new FormatException();
                }
            }
            var known = Term.Known.Contains(name) && (argument is not null || !Term.NeedsArgument.Contains(name));
            // A comparison, such as CompPinCount < 5 or IsVia = True.
            if (Comparison() is { } comparison)
            {
                var value = ReadValue();
                if (!known || comparison is not ("=" or "<>") || !bool.TryParse(value, out var truth))
                    return new Unknown(word, text[start.._pos].Trim(), true);
                return truth == (comparison == "=") ? new Term(name, argument) : new Not(new Term(name, argument));
            }
            return known ? new Term(name, argument) : new Unknown(word, text[start.._pos].Trim(), true);
        }

        private string? Comparison()
        {
            foreach (var symbol in new[] { "<=", ">=", "<>", "<", ">", "=" })
                if (Symbol(symbol)) return symbol;
            return null;
        }

        private string ReadValue()
        {
            SkipSpace();
            if (_pos < text.Length && text[_pos] is '\'' or '"') return ReadLiteral();
            var start = _pos;
            while (_pos < text.Length && (char.IsLetterOrDigit(text[_pos]) || text[_pos] is '.' or '-' or '_')) _pos++;
            return _pos > start ? text[start.._pos] : throw new FormatException();
        }

        private string ReadLiteral()
        {
            SkipSpace();
            if (_pos < text.Length && text[_pos] is '\'' or '"')
            {
                var quote = text[_pos++];
                var end = text.IndexOf(quote, _pos);
                if (end < 0) throw new FormatException();
                var value = text[_pos..end];
                _pos = end + 1;
                return value;
            }
            var start = _pos;
            while (_pos < text.Length && text[_pos] is not (',' or ')')) _pos++;
            return text[start.._pos].Trim();
        }

        private bool Keyword(string word)
        {
            SkipSpace();
            if (_pos + word.Length > text.Length || string.Compare(text, _pos, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) != 0)
                return false;
            var after = _pos + word.Length;
            if (after < text.Length && (char.IsLetterOrDigit(text[after]) || text[after] == '_')) return false;
            _pos = after;
            return true;
        }

        private bool Symbol(string symbol)
        {
            SkipSpace();
            if (string.CompareOrdinal(text, _pos, symbol, 0, symbol.Length) != 0) return false;
            _pos += symbol.Length;
            return true;
        }

        private void SkipSpace()
        {
            while (_pos < text.Length && char.IsWhiteSpace(text[_pos])) _pos++;
        }
    }
}

// A board's classes, pairs and layer names, gathered once for testing many primitives against rule scopes.
internal sealed class PcbRuleIndex
{
    public const string NetClass = "0", ComponentClass = "1", PadClass = "3", PairClass = "6";

    private readonly PcbDocument _board;
    private readonly Dictionary<(string Kind, string Name), HashSet<string>> _classes = new();
    private readonly HashSet<(string Kind, string Name)> _everything = new();
    private readonly Dictionary<string, string> _pairOfNet = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<int>> _layersByName = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, List<PcbRule>> _rulesByType = new();

    public PcbRuleIndex(PcbDocument board)
    {
        _board = board;
        foreach (var c in board.Classes.Cast<PcbObjectClass>())
        {
            var key = (c.Kind, c.Name.ToUpperInvariant());
            if (c.SuperClass) _everything.Add(key);
            if (!_classes.TryGetValue(key, out var members))
                _classes[key] = members = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            members.UnionWith(c.Members);
        }
        foreach (var pair in board.DifferentialPairs.Cast<PcbDifferentialPair>())
        {
            if (pair.PositiveNetName.Length > 0) _pairOfNet[pair.PositiveNetName] = pair.Name;
            if (pair.NegativeNetName.Length > 0) _pairOfNet[pair.NegativeNetName] = pair.Name;
        }
        for (var layer = 1; layer <= 74; layer++)
            foreach (var alias in PcbLayerNames.Aliases(layer)) AddLayerName(alias, layer);
        if (board.GetStackup() is { IsFallback: false } stackup)
            foreach (var l in stackup.Layers)
                if (l.Layer is { } id) AddLayerName(PcbLayerNames.Fold(l.Name), id);
    }

    private void AddLayerName(string name, int layer)
    {
        if (!_layersByName.TryGetValue(name, out var set)) _layersByName[name] = set = new HashSet<int>();
        set.Add(layer);
    }

    public PcbDocument Board => _board;

    public bool InClass(string kind, string name, string member)
    {
        var key = (kind, name.ToUpperInvariant());
        return _everything.Contains(key) || (_classes.TryGetValue(key, out var members) && members.Contains(member));
    }

    public string? PairOf(string net) => _pairOfNet.GetValueOrDefault(net);

    private Dictionary<string, HashSet<string>>? _netsOfSignal;

    // The nets an xSignal goes over, by its name.
    private Dictionary<string, HashSet<string>> NetsOfSignal
    {
        get
        {
            if (_netsOfSignal is not null) return _netsOfSignal;
            var netOfPad = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in _board.Pads.Cast<PcbPad>())
                if (p.ComponentIndex >= 0 && p.ComponentIndex < _board.Components.Count && Subject(p).Net is { } net)
                    netOfPad.TryAdd($"{_board.Components[p.ComponentIndex].Designator}-{p.Designator}", net);
            _netsOfSignal = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in _board.SignalPaths)
                _netsOfSignal[path.Name] = path.Pads.Select(p => netOfPad.GetValueOrDefault(p)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            return _netsOfSignal;
        }
    }

    public bool InSignal(string name, string net) => NetsOfSignal.TryGetValue(name, out var nets) && nets.Contains(net);

    public bool InSignalClass(string name, string net) => _board.SignalClasses.Where(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
        .Any(c => c.SuperClass ? NetsOfSignal.Values.Any(n => n.Contains(net)) : c.Members.Exists(m => InSignal(m, net)));

    public bool LayerNamed(string name, int layer) => _layersByName.TryGetValue(PcbLayerNames.Fold(name), out var set) && set.Contains(layer);

    public int[] LayersNamed(string name) => _layersByName.TryGetValue(PcbLayerNames.Fold(name), out var set) ? set.Order().ToArray() : [];

    // The enabled rules of a type, most important (lowest priority number) first.
    public List<PcbRule> RulesOf<TRule>(string? kind = null) where TRule : PcbRule
    {
        if (kind is null && _rulesByType.TryGetValue(typeof(TRule), out var cached)) return cached;
        var rules = _board.Rules.Where(r => r is TRule && r.Enabled && (kind is null || string.Equals(r.RuleKind, kind, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(r => r.Priority).ToList();
        if (kind is null) _rulesByType[typeof(TRule)] = rules;
        return rules;
    }

    // What a scope sees of a primitive.
    public PcbScopeSubject Subject(object primitive)
    {
        PcbComponent? Owner(int index) => index >= 0 && index < _board.Components.Count ? (PcbComponent)_board.Components[index] : null;
        string? NetOf(string? name, ushort index) => name ?? (index != 0xFFFF && index < _board.Nets.Count ? _board.Nets[index].Name : null);
        int[] Copper(int layer) => layer == 74 ? CopperLayers : [layer];
        switch (primitive)
        {
            case PcbTrack t:
                return new PcbScopeSubject { Kind = "Track", Net = NetOf(t.Net, t.NetIndex), Layer = t.Layer, Layers = [t.Layer], Component = Owner(t.ComponentIndex), IsKeepout = t.IsKeepout };
            case PcbArc a:
                return new PcbScopeSubject { Kind = "Arc", Net = NetOf(a.Net, a.NetIndex), Layer = a.Layer, Layers = [a.Layer], Component = Owner(a.ComponentIndex), IsKeepout = a.IsKeepout };
            case PcbVia v:
                return new PcbScopeSubject { Kind = "Via", Net = NetOf(v.Net, v.NetIndex), Layer = v.Layer, Layers = ViaLayers(v), Component = Owner(v.ComponentIndex), IsKeepout = v.IsKeepout };
            case PcbPad p:
                return new PcbScopeSubject { Kind = "Pad", Net = NetOf(p.Net, p.NetIndex), Layer = p.Layer, Layers = Copper(p.Layer), Component = Owner(p.ComponentIndex), Pad = p, IsKeepout = p.IsKeepout };
            case PcbFill f:
                return new PcbScopeSubject { Kind = "Fill", Net = NetOf(f.Net, f.NetIndex), Layer = f.Layer, Layers = [f.Layer], Component = Owner(f.ComponentIndex), IsKeepout = f.IsKeepout };
            case PcbRegion r:
                var pour = r.PolygonIndex != 0xFFFF && r.PolygonIndex < _board.Polygons.Count ? (PcbPolygon)_board.Polygons[r.PolygonIndex] : null;
                return new PcbScopeSubject
                {
                    Kind = pour is null ? "Region" : "Polygon", Net = NetOf(r.Net, r.NetIndex) ?? pour?.Net, Layer = r.Layer, Layers = [r.Layer],
                    Component = Owner(r.ComponentIndex), Polygon = pour, IsKeepout = r.IsKeepout,
                };
            case PcbPolygon g:
                return new PcbScopeSubject { Kind = "Polygon", Net = g.Net, Layer = g.Layer, Layers = [g.Layer], Polygon = g, IsKeepout = g.IsKeepout };
            case PcbText x:
                return new PcbScopeSubject { Kind = "Text", Layer = x.Layer, Layers = [x.Layer], Component = Owner(x.ComponentIndex), IsKeepout = x.IsKeepout };
            case PcbComponent c:
                return new PcbScopeSubject { Kind = "Component", Layer = c.Layer, Layers = [c.Layer], Component = c };
            default:
                throw new ArgumentException($"A {primitive?.GetType().Name ?? "null"} is not a board primitive a rule applies to.", nameof(primitive));
        }
    }

    private int[]? _copper;

    // The board's signal layers, top to bottom (top and bottom for a board with no stack). Internal planes are left
    // out: nothing is routed or poured on them, and their copper is what is not drawn.
    public int[] CopperLayers => _copper ??= _board.GetStackup() is { } s && s.SignalLayers.Any()
        ? s.SignalLayers.Select(l => l.Layer).OfType<int>().ToArray()
        : [1, 32];

    private (int Layer, string? Net)[]? _planes;

    // The board's internal planes, top to bottom, with the net each carries.
    public (int Layer, string? Net)[] Planes => _planes ??= _board.GetStackup() is { } s
        ? s.Planes.Where(p => p.Layer is not null).Select(p => (p.Layer!.Value, p.Net)).ToArray()
        : [];

    public int[] ViaLayers(PcbVia via)
    {
        var copper = CopperLayers;
        var from = Array.IndexOf(copper, via.StartLayer);
        var to = Array.IndexOf(copper, via.EndLayer);
        if (from < 0 || to < 0) return copper;
        if (from > to) (from, to) = (to, from);
        return copper[from..(to + 1)];
    }
}
