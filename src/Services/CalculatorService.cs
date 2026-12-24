using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WinToys.Services
{
    public class CalculationResult
    {
        public string InputExpression { get; set; }
        public string ResultText { get; set; }
        public string FullFormulaText { get; set; }
        public double NumericValue { get; set; }
    }

    public static class CalculatorService
    {
        private enum TokenType
        {
            Number,
            Identifier,
            Plus,
            Minus,
            Multiply,
            Divide,
            Modulo,
            Power,
            LParen,
            RParen,
            Comma,
            End
        }

        private struct Token
        {
            public TokenType Type;
            public string Text;
            public double NumberValue;
        }

        private static readonly HashSet<string> SupportedFunctions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "sqrt", "abs", "sin", "cos", "tan", "asin", "acos", "atan",
            "log", "log10", "ln", "exp", "round", "floor", "ceil", "pow", "max", "min"
        };

        public static CalculationResult TryEvaluate(string rawInput)
        {
            if (string.IsNullOrWhiteSpace(rawInput)) return null;

            string trimmed = rawInput.Trim();
            // Do not hijack translation, folder, or AI prefixes
            if (trimmed.StartsWith("|") || trimmed.StartsWith("｜") ||
                trimmed.StartsWith(">") || trimmed.StartsWith("＞") || trimmed.StartsWith("》") ||
                trimmed.StartsWith("?") || trimmed.StartsWith("？")) return null;

            string normalized = Normalize(trimmed);
            if (normalized.Length == 0) return null;

            List<Token> tokens;
            bool hasOperation;
            if (!Tokenize(normalized, out tokens, out hasOperation))
            {
                return null;
            }

            // Plain numbers like "360" or "(123)" without an operator/function should not override app search
            if (!hasOperation)
            {
                return null;
            }

            try
            {
                Parser parser = new Parser(tokens);
                double value = parser.ParseExpression();
                if (!parser.IsAtEnd()) return null;
                if (double.IsNaN(value) || double.IsInfinity(value)) return null;

                string resultText = FormatResult(value);
                if (string.IsNullOrEmpty(resultText)) return null;

                CalculationResult calc = new CalculationResult();
                calc.InputExpression = trimmed;
                calc.NumericValue = value;
                calc.ResultText = resultText;
                calc.FullFormulaText = trimmed + " = " + resultText;
                return calc;
            }
            catch
            {
                return null;
            }
        }

        private static string Normalize(string input)
        {
            StringBuilder sb = new StringBuilder(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                char c = input[i];
                if (c >= '０' && c <= '９')
                {
                    sb.Append((char)('0' + (c - '０')));
                    continue;
                }
                switch (c)
                {
                    case '＋': sb.Append('+'); break;
                    case '－':
                    case '—':
                    case '–': sb.Append('-'); break;
                    case '×':
                    case '＊': sb.Append('*'); break;
                    case '÷':
                    case '／': sb.Append('/'); break;
                    case '％': sb.Append('%'); break;
                    case '（': sb.Append('('); break;
                    case '）': sb.Append(')'); break;
                    case '．': sb.Append('.'); break;
                    case '，': sb.Append(','); break;
                    case '＾': sb.Append('^'); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString().Trim();
        }

        private static bool Tokenize(string s, out List<Token> tokens, out bool hasOperation)
        {
            tokens = new List<Token>();
            hasOperation = false;
            int i = 0;
            while (i < s.Length)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }

                if (char.IsDigit(c) || c == '.')
                {
                    int start = i;
                    bool seenDot = (c == '.');
                    i++;
                    while (i < s.Length)
                    {
                        char nc = s[i];
                        if (char.IsDigit(nc))
                        {
                            i++;
                        }
                        else if (nc == '.' && !seenDot)
                        {
                            seenDot = true;
                            i++;
                        }
                        else
                        {
                            break;
                        }
                    }

                    // Support scientific notation like 1e5 or 1.5e-3
                    if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
                    {
                        int expPos = i + 1;
                        if (expPos < s.Length && (s[expPos] == '+' || s[expPos] == '-')) expPos++;
                        if (expPos < s.Length && char.IsDigit(s[expPos]))
                        {
                            i = expPos;
                            while (i < s.Length && char.IsDigit(s[i])) i++;
                        }
                    }

                    string numStr = s.Substring(start, i - start);
                    double val;
                    if (!double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out val))
                    {
                        return false;
                    }

                    tokens.Add(new Token { Type = TokenType.Number, Text = numStr, NumberValue = val });
                    continue;
                }

                if (char.IsLetter(c))
                {
                    int start = i;
                    i++;
                    while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                    string ident = s.Substring(start, i - start);
                    string lower = ident.ToLowerInvariant();
                    if (lower != "pi" && lower != "e" && !SupportedFunctions.Contains(lower))
                    {
                        return false;
                    }
                    if (SupportedFunctions.Contains(lower))
                    {
                        hasOperation = true;
                    }
                    tokens.Add(new Token { Type = TokenType.Identifier, Text = lower });
                    continue;
                }

                switch (c)
                {
                    case '+':
                        tokens.Add(new Token { Type = TokenType.Plus, Text = "+" });
                        hasOperation = true;
                        i++;
                        break;
                    case '-':
                        tokens.Add(new Token { Type = TokenType.Minus, Text = "-" });
                        hasOperation = true;
                        i++;
                        break;
                    case '*':
                        if (i + 1 < s.Length && s[i + 1] == '*')
                        {
                            tokens.Add(new Token { Type = TokenType.Power, Text = "**" });
                            i += 2;
                        }
                        else
                        {
                            tokens.Add(new Token { Type = TokenType.Multiply, Text = "*" });
                            i++;
                        }
                        hasOperation = true;
                        break;
                    case '/':
                        tokens.Add(new Token { Type = TokenType.Divide, Text = "/" });
                        hasOperation = true;
                        i++;
                        break;
                    case '%':
                        tokens.Add(new Token { Type = TokenType.Modulo, Text = "%" });
                        hasOperation = true;
                        i++;
                        break;
                    case '^':
                        tokens.Add(new Token { Type = TokenType.Power, Text = "^" });
                        hasOperation = true;
                        i++;
                        break;
                    case '(':
                        tokens.Add(new Token { Type = TokenType.LParen, Text = "(" });
                        i++;
                        break;
                    case ')':
                        tokens.Add(new Token { Type = TokenType.RParen, Text = ")" });
                        i++;
                        break;
                    case ',':
                        tokens.Add(new Token { Type = TokenType.Comma, Text = "," });
                        i++;
                        break;
                    default:
                        return false;
                }
            }

            if (tokens.Count == 0) return false;
            tokens.Add(new Token { Type = TokenType.End, Text = "" });
            return true;
        }

        private static string FormatResult(double value)
        {
            if (Math.Abs(value) < 1e-13) value = 0.0;

            // Clean up binary floating point artifacts like 0.1 + 0.2 = 0.30000000000000004
            if (Math.Abs(value) < 1e14 && Math.Abs(value) > 1e-10)
            {
                double rounded = Math.Round(value, 12);
                if (Math.Abs(value - rounded) < 1e-12 * Math.Max(1.0, Math.Abs(value)))
                {
                    value = rounded;
                }
            }

            if (Math.Abs(value) >= 1e15 || (value != 0.0 && Math.Abs(value) < 1e-9))
            {
                return value.ToString("G12", CultureInfo.InvariantCulture);
            }

            decimal dec;
            try
            {
                dec = Convert.ToDecimal(value);
                string s = dec.ToString("0.############", CultureInfo.InvariantCulture);
                if (s == "-0") s = "0";
                return s;
            }
            catch
            {
                return value.ToString("G12", CultureInfo.InvariantCulture);
            }
        }

        private sealed class Parser
        {
            private readonly List<Token> _tokens;
            private int _pos;

            public Parser(List<Token> tokens)
            {
                _tokens = tokens;
                _pos = 0;
            }

            private Token Current { get { return _tokens[_pos]; } }

            public bool IsAtEnd()
            {
                return Current.Type == TokenType.End;
            }

            public double ParseExpression()
            {
                return ParseAdditive();
            }

            private double ParseAdditive()
            {
                double left = ParseMultiplicative();
                while (Current.Type == TokenType.Plus || Current.Type == TokenType.Minus)
                {
                    TokenType op = Current.Type;
                    _pos++;
                    double right = ParseMultiplicative();
                    left = (op == TokenType.Plus) ? (left + right) : (left - right);
                }
                return left;
            }

            private double ParseMultiplicative()
            {
                double left = ParsePower();
                while (true)
                {
                    if (Current.Type == TokenType.Multiply)
                    {
                        _pos++;
                        left *= ParsePower();
                    }
                    else if (Current.Type == TokenType.Divide)
                    {
                        _pos++;
                        double denom = ParsePower();
                        if (denom == 0.0) throw new DivideByZeroException();
                        left /= denom;
                    }
                    else if (Current.Type == TokenType.Modulo)
                    {
                        _pos++;
                        if (CanStartPrimary(Current.Type))
                        {
                            double modRight = ParsePower();
                            if (modRight == 0.0) throw new DivideByZeroException();
                            left = left % modRight;
                        }
                        else
                        {
                            // Postfix percentage e.g. 50% -> 0.5, 200 * 15% -> 30
                            left = left / 100.0;
                        }
                    }
                    else if (Current.Type == TokenType.LParen || Current.Type == TokenType.Identifier)
                    {
                        // Implicit multiplication: 2(3+4) or (1+2)(3+4) or 2pi
                        left *= ParsePower();
                    }
                    else
                    {
                        break;
                    }
                }
                return left;
            }

            private bool CanStartPrimary(TokenType t)
            {
                return t == TokenType.Number ||
                       t == TokenType.Identifier ||
                       t == TokenType.LParen ||
                       t == TokenType.Plus ||
                       t == TokenType.Minus;
            }

            private double ParsePower()
            {
                double baseVal = ParseUnary();
                if (Current.Type == TokenType.Power)
                {
                    _pos++;
                    double expVal = ParsePower(); // Right-associative
                    return Math.Pow(baseVal, expVal);
                }
                return baseVal;
            }

            private double ParseUnary()
            {
                if (Current.Type == TokenType.Plus)
                {
                    _pos++;
                    return ParseUnary();
                }
                if (Current.Type == TokenType.Minus)
                {
                    _pos++;
                    return -ParseUnary();
                }
                return ParsePrimary();
            }

            private double ParsePrimary()
            {
                if (Current.Type == TokenType.Number)
                {
                    double val = Current.NumberValue;
                    _pos++;
                    return val;
                }

                if (Current.Type == TokenType.LParen)
                {
                    _pos++;
                    double val = ParseExpression();
                    if (Current.Type != TokenType.RParen)
                    {
                        throw new InvalidOperationException("Missing )");
                    }
                    _pos++;
                    return val;
                }

                if (Current.Type == TokenType.Identifier)
                {
                    string name = Current.Text;
                    _pos++;

                    if (Current.Type == TokenType.LParen)
                    {
                        _pos++;
                        List<double> args = new List<double>();
                        if (Current.Type != TokenType.RParen)
                        {
                            args.Add(ParseExpression());
                            while (Current.Type == TokenType.Comma)
                            {
                                _pos++;
                                args.Add(ParseExpression());
                            }
                        }
                        if (Current.Type != TokenType.RParen)
                        {
                            throw new InvalidOperationException("Missing )");
                        }
                        _pos++;
                        return EvaluateFunction(name, args);
                    }

                    if (name == "pi") return Math.PI;
                    if (name == "e") return Math.E;
                    throw new InvalidOperationException("Unknown constant: " + name);
                }

                throw new InvalidOperationException("Unexpected token: " + Current.Text);
            }

            private static double EvaluateFunction(string name, List<double> args)
            {
                switch (name)
                {
                    case "sqrt": RequireArgs(args, 1); return Math.Sqrt(args[0]);
                    case "abs": RequireArgs(args, 1); return Math.Abs(args[0]);
                    case "sin": RequireArgs(args, 1); return Math.Sin(args[0]);
                    case "cos": RequireArgs(args, 1); return Math.Cos(args[0]);
                    case "tan": RequireArgs(args, 1); return Math.Tan(args[0]);
                    case "asin": RequireArgs(args, 1); return Math.Asin(args[0]);
                    case "acos": RequireArgs(args, 1); return Math.Acos(args[0]);
                    case "atan": RequireArgs(args, 1); return Math.Atan(args[0]);
                    case "log":
                        if (args.Count == 1) return Math.Log10(args[0]);
                        RequireArgs(args, 2);
                        return Math.Log(args[0], args[1]);
                    case "log10": RequireArgs(args, 1); return Math.Log10(args[0]);
                    case "ln": RequireArgs(args, 1); return Math.Log(args[0]);
                    case "exp": RequireArgs(args, 1); return Math.Exp(args[0]);
                    case "round":
                        if (args.Count == 1) return Math.Round(args[0]);
                        RequireArgs(args, 2);
                        return Math.Round(args[0], (int)args[1]);
                    case "floor": RequireArgs(args, 1); return Math.Floor(args[0]);
                    case "ceil": RequireArgs(args, 1); return Math.Ceiling(args[0]);
                    case "pow": RequireArgs(args, 2); return Math.Pow(args[0], args[1]);
                    case "max":
                        if (args.Count == 0) throw new ArgumentException();
                        double maxV = args[0];
                        for (int i = 1; i < args.Count; i++) if (args[i] > maxV) maxV = args[i];
                        return maxV;
                    case "min":
                        if (args.Count == 0) throw new ArgumentException();
                        double minV = args[0];
                        for (int i = 1; i < args.Count; i++) if (args[i] < minV) minV = args[i];
                        return minV;
                    default:
                        throw new InvalidOperationException("Unsupported function: " + name);
                }
            }

            private static void RequireArgs(List<double> args, int count)
            {
                if (args.Count != count) throw new ArgumentException();
            }
        }
    }
}
