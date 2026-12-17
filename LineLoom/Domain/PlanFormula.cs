using System.Globalization;

namespace LineLoom.Domain;

/// <summary>
/// A formula typed by the planners, such as [Qnty] * [Sw mn] or [ETD] - 14: numbers, [column] names, + - * / and brackets.
/// A value is a number (decimal), a date (DateOnly) or empty (null); anything worked out from an empty value is empty.
/// </summary>
public static class PlanFormula
{
    /// <summary>The built-in columns a formula can use. Capitals matter, as in the sheet: [Cut] is a date, [cut] a quantity.</summary>
    public static readonly string[] Numbers = { "Qnty", "Sw mn", "Tot mn", "Planned Effi %", "Eff%", "cut", "input", "output", "balance", "to be produced", "Days" };
    public static readonly string[] Dates = { "ETD", "Date", "Marker ready date", "Cut", "Input", "Output", "Stock", "ACT ETD" };

    /// <summary>Built-in columns whose calculation can be replaced, in the order they are worked out.</summary>
    public static readonly string[] Changeable = { "Tot mn", "to be produced", "balance" };

    /// <summary>The standard name when <paramref name="name"/> is a changeable built-in column.</summary>
    public static string? ChangeableName(string? name) => Changeable.FirstOrDefault(c => c.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase));

    private sealed class FormulaException : Exception
    {
        public FormulaException(string message) : base(message) { }
    }

    /// <summary>Null when the formula can be used, otherwise what is wrong with it.</summary>
    public static string? Check(string formula, IEnumerable<string> typedColumns)
    {
        // every column gets a sample value of its kind, so that [ETD] * 2 is refused here and not on the plan
        var sample = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var n in typedColumns) sample[n] = 1m;
        foreach (var n in Numbers) sample[n] = 1m;
        foreach (var n in Dates) sample[n] = new DateOnly(2000, 6, 15);
        try { new Reader(formula, sample).All(); return null; }
        catch (FormulaException e) { return e.Message; }
        catch (Exception e) when (e is OverflowException or ArgumentOutOfRangeException) { return "The result is too big."; }
    }

    /// <summary>The value for one row; "#ERR" when the formula no longer fits the columns.</summary>
    public static object? Value(string formula, IReadOnlyDictionary<string, object?> row)
    {
        try { return new Reader(formula, row).All(); }
        catch (Exception e) when (e is FormulaException or OverflowException or ArgumentOutOfRangeException) { return "#ERR"; }
    }

    /// <summary>
    /// The columns of one row: the standard values, then the changed built-in formulas, then the columns the planners typed
    /// (usable by name when they hold a number). <paramref name="dates"/> is null for a completed order.
    /// </summary>
    public static Dictionary<string, object?> Row(PlanLine line, PlanRow r, PlanDates? dates, IEnumerable<OrderBookMaster> typed, IEnumerable<OrderBookMaster> changed)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        var own = r.ExtraValues();
        foreach (var column in typed)
            values[column.Name] = decimal.TryParse(own.GetValueOrDefault(column.Id.ToString()), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : null;
        values["Qnty"] = (decimal)r.Qty;
        values["Sw mn"] = r.Smv;
        values["Tot mn"] = r.Qty * r.Smv;
        values["Planned Effi %"] = r.PlannedEff;
        values["Eff%"] = r.Eff ?? line.Efficiency;
        values["cut"] = (decimal)r.CutQty;
        values["input"] = (decimal)r.InputQty;
        values["output"] = (decimal)r.OutputQty;
        values["balance"] = (decimal)(r.OutputQty - r.Qty);
        values["to be produced"] = r.ToSew * r.Smv;
        values["Days"] = dates?.Days;
        values["ETD"] = PlanColumns.Etd(line, r, dates);
        values["Date"] = r.Etd?.AddDays(-line.DueBefore);
        values["Marker ready date"] = dates?.MarkerReady;
        values["Cut"] = dates?.Cut;
        values["Input"] = dates?.Input;
        values["Output"] = dates?.Output;
        values["Stock"] = dates?.Stock;
        values["ACT ETD"] = r.ActEtd ?? dates?.Output.AddDays(line.ExFactoryAfter);
        var formulas = changed.Where(c => !string.IsNullOrWhiteSpace(c.Formula)).ToList();
        foreach (var name in Changeable)
            if (formulas.FirstOrDefault(c => ChangeableName(c.Name) == name) is { } f) values[name] = Value(f.Formula!, values);
        return values;
    }

    /// <summary>The value as shown on the screen.</summary>
    public static string Text(object? value) => value switch
    {
        decimal n => n.ToString("#,##0.##", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("dd-MMM", CultureInfo.InvariantCulture),
        null => "",
        _ => value.ToString() ?? "",
    };

    private sealed class Reader
    {
        private readonly string _text;
        private readonly IReadOnlyDictionary<string, object?> _row;
        private int _at, _depth;

        public Reader(string text, IReadOnlyDictionary<string, object?> row) { _text = text; _row = row; }

        public object? All()
        {
            var value = Sum();
            if (Peek() != '\0') throw new FormulaException($"Not understood from '{_text[_at..]}'. Use + - * / ( ) and put column names in [ ].");
            return value;
        }

        private char Peek()
        {
            while (_at < _text.Length && char.IsWhiteSpace(_text[_at])) _at++;
            if (_at >= _text.Length) return '\0';
            // the signs as typed in Word or copied from a message
            return _text[_at] switch { '−' => '-', '–' => '-', '×' => '*', '÷' => '/', var c => c };
        }

        private object? Sum()
        {
            var left = Product();
            while (Peek() is '+' or '-')
            {
                var op = Peek(); _at++;
                left = Add(left, op, Product());
            }
            return left;
        }

        private object? Product()
        {
            var left = Single();
            while (Peek() is '*' or '/')
            {
                var op = Peek(); _at++;
                var right = Single();
                if (left is DateOnly || right is DateOnly) throw new FormulaException("A date cannot be multiplied or divided.");
                left = left is decimal a && right is decimal b ? op == '*' ? a * b : b == 0 ? null : a / b : null;
            }
            return left;
        }

        // an empty value has no kind, so it makes the result empty
        private static object? Add(object? left, char op, object? right) => (left, right) switch
        {
            (null, _) or (_, null) => null,
            (decimal a, decimal b) => op == '+' ? a + b : a - b,
            (DateOnly d, decimal n) => d.AddDays((int)Math.Round(op == '+' ? n : -n)),
            (decimal n, DateOnly d) when op == '+' => d.AddDays((int)Math.Round(n)),
            (DateOnly a, DateOnly b) when op == '-' => (decimal)(a.DayNumber - b.DayNumber),
            _ => throw new FormulaException("Dates can only be: date + days, date - days, or date - date."),
        };

        private object? Single()
        {
            if (++_depth > 50) throw new FormulaException("The formula has too many brackets or signs.");
            try
            {
                var c = Peek();
                if (c == '-')
                {
                    _at++;
                    return Single() switch { decimal n => -n, null => null, _ => throw new FormulaException("A date cannot be made negative.") };
                }
                if (c == '(')
                {
                    _at++;
                    var inside = Sum();
                    if (Peek() != ')') throw new FormulaException("A ) is missing.");
                    _at++;
                    return inside;
                }
                if (c == '[')
                {
                    var end = _text.IndexOf(']', _at);
                    if (end < 0) throw new FormulaException("A ] is missing.");
                    var name = _text[(_at + 1)..end];
                    _at = end + 1;
                    return _row.TryGetValue(name, out var v) ? v : throw new FormulaException($"There is no column [{name}] a formula can use. Capital letters must match.");
                }
                if (char.IsAsciiDigit(c) || c == '.')
                {
                    var start = _at;
                    while (_at < _text.Length && (char.IsAsciiDigit(_text[_at]) || _text[_at] == '.')) _at++;
                    return decimal.TryParse(_text[start.._at], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
                        ? number : throw new FormulaException($"'{_text[start.._at]}' is not a number.");
                }
                throw new FormulaException(c == '\0' ? "The formula is not finished." : $"'{c}' is not understood. Put column names in [ ].");
            }
            finally { _depth--; }
        }
    }
}
