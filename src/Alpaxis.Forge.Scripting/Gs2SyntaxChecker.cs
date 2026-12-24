using System.Runtime.CompilerServices;

namespace Alpaxis.Forge.Scripting;

/// <summary>
/// The recursive-descent syntax check. Recursion is bounded by the
/// nesting limit (180 levels) and by a stack probe, error recovery always makes progress, and at most 60 errors are reported.
/// </summary>
internal sealed class Gs2SyntaxChecker
{
    private const int MaximumErrors = 60;
    private const int MaximumDepth = 180;

    private static readonly HashSet<string> AssignmentOperators = new(StringComparer.Ordinal)
    {
        "=", ":=", "+=", "-=", "*=", "/=", "^=", "%=", "@=", "|=", "&=", "<<=", ">>=",
    };

    private readonly DiagnosticSink _diagnostics;
    private readonly HashSet<string> _commands;
    private readonly List<Gs2Token> _tokens;
    private int _index;
    private int _depth;
    private int _errors;
    private int _rangeDepth;
    private bool _aborted;

    public Gs2SyntaxChecker(string source, HashSet<string> commands, DiagnosticSink diagnostics)
    {
        _diagnostics = diagnostics;
        _commands = commands;
        _tokens = Gs2Tokenizer.Tokenize(source, diagnostics);
    }

    /// <summary>Checks the whole script; true when the check was aborted (too many errors or too deep).</summary>
    public bool Run()
    {
        while (!AtEnd() && !_aborted)
        {
            int before = _index;
            if (IsOperator("}")) { Error(Peek(), "Unexpected '}'"); ++_index; continue; }
            ParseBodyStatement();
            if (_index == before) ++_index;
        }
        return _aborted;
    }

    private Gs2Token Peek(int offset = 0) => _tokens[Math.Min(_index + offset, _tokens.Count - 1)];

    private Gs2Token Previous() => _tokens[_index == 0 ? 0 : Math.Min(_index, _tokens.Count) - 1];

    private bool AtEnd() => Peek().Kind == Gs2TokenKind.End;

    private bool IsOperator(string text, int offset = 0)
    {
        Gs2Token token = Peek(offset);
        return token.Kind == Gs2TokenKind.Operator && token.Text == text;
    }

    private bool IsKeyword(string text, int offset = 0)
    {
        Gs2Token token = Peek(offset);
        return token.Kind == Gs2TokenKind.Keyword && token.Text == text;
    }

    private bool AcceptOperator(string text)
    {
        if (!IsOperator(text)) return false;
        ++_index;
        return true;
    }

    private static bool IsValueToken(Gs2Token token) => token.Kind is Gs2TokenKind.Identifier or Gs2TokenKind.Number or Gs2TokenKind.String or Gs2TokenKind.Message;

    private void Error(Gs2Token token, string message)
    {
        if (_aborted) return;
        if (++_errors > MaximumErrors) { _aborted = true; return; }
        bool end = token.Kind == Gs2TokenKind.End;
        int start = end ? (token.Start == 0 ? 0 : token.Start - 1) : token.Start;
        _diagnostics.Add(DiagnosticSeverity.Error, start, Math.Max(start + 1, end ? token.Start : token.End), message);
    }

    private void ErrorAfterPrevious(string message)
    {
        Gs2Token token = Previous();
        int end = token.End;
        int start = end > token.Start ? end - 1 : end;
        if (_aborted) return;
        if (++_errors > MaximumErrors) { _aborted = true; return; }
        _diagnostics.Add(DiagnosticSeverity.Error, start, Math.Max(start + 1, end), message);
    }

    private bool ExpectOperator(string text, string message)
    {
        if (AcceptOperator(text)) return true;
        if (IsOperator("}") || AtEnd()) ErrorAfterPrevious(message); else Error(Peek(), message);
        return false;
    }

    private bool Enter()
    {
        if (++_depth > MaximumDepth || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            Error(Peek(), "Nested too deeply to analyze");
            _aborted = true;
            return false;
        }
        return true;
    }

    private void Leave() => --_depth;

    private void Synchronize()
    {
        while (!AtEnd() && !_aborted)
        {
            if (IsOperator(";")) { ++_index; return; }
            if (IsOperator("}")) return;
            Gs2Token token = Peek();
            if (token.Kind == Gs2TokenKind.Keyword && token.Text is "function" or "public" or "if" or "for" or "while" or "do" or "switch" or "return" or "with" or "const" or "enum") return;
            ++_index;
        }
    }

    private void ParseBodyStatement()
    {
        if (IsKeyword("function") && !IsOperator("(", 1)) { ParseFunctionDeclaration(); return; }
        if (ModifiersBeforeFunction() > 0) { ParseFunctionDeclaration(); return; }
        ParseStatement();
    }

    // The words of the language that are names for the tokenizer: they start a statement but are not commands, whatever the API lists.
    private static readonly string[] DeclarationWords = ["private", "protected", "static", "final", "override"];

    private static bool IsLanguageWord(string word) => word.Equals("import", StringComparison.OrdinalIgnoreCase);

    // The count of modifier words ("public", "private", "static"...) in front of a "function" keyword at an offset; 0 when there are none
    // or the words are not followed by "function" (then they are ordinary names).
    private int ModifiersBeforeFunction(int offset = 0)
    {
        int count = 0;
        while (count < 8)
        {
            Gs2Token token = Peek(offset + count);
            bool modifier = (token.Kind == Gs2TokenKind.Keyword && token.Text == "public")
                || (token.Kind == Gs2TokenKind.Identifier && DeclarationWords.Contains(token.Text, StringComparer.OrdinalIgnoreCase));
            if (!modifier) break;
            ++count;
        }

        return count > 0 && IsKeyword("function", offset + count) ? count : 0;
    }

    private void ParseFunctionDeclaration()
    {
        _index += ModifiersBeforeFunction();
        ++_index;
        if (Peek().Kind != Gs2TokenKind.Identifier) { Error(Peek(), "Expected a function name"); Synchronize(); return; }
        ++_index;
        while (IsOperator(".") && Peek(1).Kind == Gs2TokenKind.Identifier) _index += 2;
        if (!ExpectOperator("(", "Expected '(' after the function name")) { Synchronize(); return; }
        if (!ParseArguments(")")) { Synchronize(); return; }
        if (IsKeyword("function") || ModifiersBeforeFunction() > 0 || IsKeyword("public") || IsOperator("}") || AtEnd()) return;
        ParseStatement();
    }

    private bool ParseBlock()
    {
        Gs2Token opener = Peek();
        ++_index;
        if (!Enter()) return false;
        while (!AtEnd() && !IsOperator("}") && !_aborted)
        {
            int before = _index;
            ParseBodyStatement();
            if (_index == before) ++_index;
        }
        Leave();
        if (IsOperator("}")) { ++_index; return true; }
        Error(opener, "Unclosed '{'");
        return false;
    }

    private bool ParseCondition(string what)
    {
        if (!ExpectOperator("(", "Expected '(' after '" + what + "'")) return false;
        if (!ParseExpression()) return false;
        return ExpectOperator(")", "Expected ')'");
    }

    private void ParseControlBody()
    {
        if (IsOperator("}") || AtEnd()) { ErrorAfterPrevious("Expected a statement"); return; }
        ParseStatement();
    }

    private void ParseIfTail()
    {
        if (!ParseCondition("if")) { Synchronize(); return; }
        ParseControlBody();
        if (IsKeyword("else")) { ++_index; ParseControlBody(); }
        else if (IsKeyword("elseif"))
        {
            ++_index;
            if (!Enter()) return;
            ParseIfTail();
            Leave();
        }
    }

    private void ParseStatement()
    {
        if (_aborted || !Enter()) return;
        ParseStatementInner();
        Leave();
    }

    private void ParseStatementInner()
    {
        Gs2Token token = Peek();
        if (IsOperator(";")) { ++_index; return; }
        if (IsOperator("{")) { ParseBlock(); return; }
        if (token.Kind == Gs2TokenKind.Keyword)
        {
            string word = token.Text;
            switch (word)
            {
                case "if": ++_index; ParseIfTail(); return;
                case "while":
                case "with":
                    ++_index;
                    if (!ParseCondition(word)) { Synchronize(); return; }
                    ParseControlBody();
                    return;
                case "do":
                    ++_index;
                    ParseControlBody();
                    if (IsKeyword("while"))
                    {
                        ++_index;
                        if (ParseCondition("while")) ExpectOperator(";", "Missing ';' after do-while"); else Synchronize();
                    }
                    else { Error(Peek(), "Expected 'while' after the do body"); Synchronize(); }
                    return;
                case "for": ParseFor(); return;
                case "switch": ParseSwitch(); return;
                case "return":
                    ++_index;
                    if (!IsOperator(";") && !IsOperator("}") && !AtEnd())
                    {
                        if (!ParseExpression()) { Synchronize(); return; }
                    }
                    EndOfJump("return");
                    return;
                case "break":
                case "continue":
                    ++_index;
                    if (Peek().Kind == Gs2TokenKind.Identifier) ++_index;
                    EndOfJump(word);
                    return;
                case "goto":
                    ++_index;
                    if (Peek().Kind != Gs2TokenKind.Identifier) { Error(Peek(), "Expected a label after 'goto'"); Synchronize(); return; }
                    ++_index;
                    ExpectOperator(";", "Missing ';' after goto");
                    return;
                case "const": ParseConst(); return;
                case "enum": ParseEnum(); return;
                case "new" when Peek(1).Kind == Gs2TokenKind.Identifier || IsOperator("(", 1): ParseNewStatement(); return;
                case "else":
                case "elseif":
                    Error(token, "'" + word + "' without a matching 'if'");
                    ++_index;
                    return;
                case "case":
                case "default":
                    Error(token, "'" + word + "' outside of a switch");
                    ++_index;
                    Synchronize();
                    return;
            }
        }
        if (token.Kind == Gs2TokenKind.Identifier && IsOperator(":", 1) && !IsOperator(":", 2))
        {
            _index += 2;
            if (!IsOperator("}") && !AtEnd()) ParseStatement();
            return;
        }
        if (token.Kind == Gs2TokenKind.Identifier && IsLegacyCommand()) { SkipLegacyCommand(); return; }
        ParseExpressionStatement();
    }

    private void EndOfJump(string what)
    {
        if (AcceptOperator(";")) return;
        if (IsOperator("}")) return;
        ErrorAfterPrevious("Missing ';' after " + what);
        Synchronize();
    }

    private void ParseExpressionStatement()
    {
        if (!ParseExpression()) { Synchronize(); return; }
        while (IsOperator(","))
        {
            ++_index;
            if (!ParseExpression()) { Synchronize(); return; }
        }
        if (AcceptOperator(";")) return;
        if (IsOperator("}") || AtEnd()) return;
        ErrorAfterPrevious("Missing ';'");
        Synchronize();
    }

    /// <summary>A GS1 command: an identifier followed by a value, a keyword (other than else/elseif/xor/in), ',' or '#'.</summary>
    private bool IsLegacyCommand()
    {
        Gs2Token next = Peek(1);
        return IsValueToken(next)
            || (next.Kind == Gs2TokenKind.Operator && next.Text is "," or "#")
            || (next.Kind == Gs2TokenKind.Keyword && next.Text is not ("else" or "elseif" or "xor" or "in"));
    }

    private void SkipLegacyCommand()
    {
        Gs2Token command = Peek();
        if (_commands.Count > 0 && !IsLanguageWord(command.Text) && !_commands.Contains(command.Text.ToLowerInvariant()))
        {
            if (++_errors > MaximumErrors) { _aborted = true; return; }
            _diagnostics.Add(DiagnosticSeverity.Warning, command.Start, command.End, "Unknown command '" + command.Text + "'");
        }
        int braces = 0;
        while (!AtEnd())
        {
            if (IsOperator("{")) ++braces;
            else if (IsOperator("}")) { if (braces == 0) return; --braces; }
            else if (IsOperator(";") && braces == 0) { ++_index; return; }
            ++_index;
        }
    }

    private void ParseConst()
    {
        ++_index;
        if (Peek().Kind != Gs2TokenKind.Identifier) { Error(Peek(), "Expected a constant name"); Synchronize(); return; }
        ++_index;
        if (!ExpectOperator("=", "Expected '=' in the constant declaration") || !ParseExpression()) { Synchronize(); return; }
        AcceptOperator(";");
    }

    private void ParseEnum()
    {
        ++_index;
        if (Peek().Kind == Gs2TokenKind.Identifier) ++_index;
        if (!ExpectOperator("{", "Expected '{' to start the enum")) { Synchronize(); return; }
        while (!AtEnd() && !IsOperator("}") && !_aborted)
        {
            if (Peek().Kind != Gs2TokenKind.Identifier) { Error(Peek(), "Expected an enum member name"); Synchronize(); return; }
            ++_index;
            if (AcceptOperator("=") && !ParseExpression()) { Synchronize(); return; }
            if (!AcceptOperator(",")) break;
        }
        if (!ExpectOperator("}", "Expected '}' to close the enum")) { Synchronize(); return; }
        AcceptOperator(";");
    }

    private void ParseFor()
    {
        ++_index;
        if (!ExpectOperator("(", "Expected '(' after 'for'")) { Synchronize(); return; }
        if (!IsOperator(";") && !ParseExpression()) { Synchronize(); return; }
        if (AcceptOperator(":"))
        {
            if (!ParseExpression() || !ExpectOperator(")", "Expected ')'")) { Synchronize(); return; }
            ParseControlBody();
            return;
        }
        if (!ExpectOperator(";", "Expected ';' in the for loop")) { Synchronize(); return; }
        if (!IsOperator(";") && !ParseExpression()) { Synchronize(); return; }
        if (!ExpectOperator(";", "Expected ';' in the for loop")) { Synchronize(); return; }
        if (!IsOperator(")"))
        {
            if (!ParseExpression()) { Synchronize(); return; }
            AcceptOperator(";");
        }
        if (!ExpectOperator(")", "Expected ')'")) { Synchronize(); return; }
        ParseControlBody();
    }

    private void ParseSwitch()
    {
        ++_index;
        if (!ParseCondition("switch")) { Synchronize(); return; }
        Gs2Token opener = Peek();
        if (!ExpectOperator("{", "Expected '{' to start the switch")) { Synchronize(); return; }
        while (!AtEnd() && !IsOperator("}") && !_aborted)
        {
            int before = _index;
            if (IsKeyword("case"))
            {
                ++_index;
                if (!ParseExpression() || !ExpectOperator(":", "Expected ':' after the case value")) Synchronize();
            }
            else if (IsKeyword("default"))
            {
                ++_index;
                if (!ExpectOperator(":", "Expected ':' after 'default'")) Synchronize();
            }
            else ParseBodyStatement();
            if (_index == before) ++_index;
        }
        if (!AcceptOperator("}")) Error(opener, "Unclosed switch");
    }

    private void ParseNewStatement()
    {
        ++_index;
        if (AcceptOperator("("))
        {
            if (!ParseExpression() || !ExpectOperator(")", "Expected ')'")) { Synchronize(); return; }
        }
        else ++_index;
        if (!ExpectOperator("(", "Expected '(' after the class name")) { Synchronize(); return; }
        if (!ParseArguments(")")) { Synchronize(); return; }
        if (IsOperator("{")) { ParseBlock(); return; }
        if (IsOperator(".") || IsOperator("[") || IsOperator("("))
        {
            while (!AtEnd() && !IsOperator(";") && !IsOperator("}")) ++_index;
        }
        AcceptOperator(";");
    }

    private bool ParseArguments(string close)
    {
        if (AcceptOperator(close)) return true;
        int open = _index == 0 ? 0 : _index - 1;
        if (LooksLikeLegacyText(open)) { SkipToMatching(open); return true; }
        if (!ParseExpression()) return false;
        while (AcceptOperator(","))
        {
            if (IsOperator(close)) break;
            if (!ParseExpression()) return false;
        }
        return ExpectOperator(close, "Expected '" + close + "'");
    }

    /// <summary>GS1 text in an argument list: two adjacent values, "(," or ",,", or ".#x".</summary>
    private bool LooksLikeLegacyText(int open)
    {
        if (open >= _tokens.Count || _tokens[open].Text != "(") return false;
        int nesting = 0;
        Gs2Token before = _tokens[open];
        for (int cursor = open + 1; cursor < _tokens.Count; ++cursor)
        {
            Gs2Token token = _tokens[cursor];
            if (token.Kind == Gs2TokenKind.End || (token.Kind == Gs2TokenKind.Operator && token.Text is ";" or "{" or "}")) return false;
            if (token.Kind == Gs2TokenKind.Operator && token.Text == "(") ++nesting;
            else if (token.Kind == Gs2TokenKind.Operator && token.Text == ")")
            {
                if (nesting == 0) return false;
                --nesting;
            }
            else if (token.Kind == Gs2TokenKind.Operator && token.Text == "," && before.Kind == Gs2TokenKind.Operator && before.Text is "(" or ",") return true;
            else if (IsValueToken(token) && IsValueToken(before)) return true;
            else if (token.Kind == Gs2TokenKind.Message && before.Kind == Gs2TokenKind.Operator && before.Text == ".") return true;
            before = token;
        }
        return false;
    }

    private void SkipToMatching(int open)
    {
        int nesting = 0;
        for (int cursor = open; cursor < _tokens.Count; ++cursor)
        {
            Gs2Token token = _tokens[cursor];
            if (token.Kind != Gs2TokenKind.Operator) continue;
            if (token.Text == "(") ++nesting;
            else if (token.Text == ")" && --nesting == 0) { _index = cursor + 1; return; }
        }
    }

    private bool ParseExpression()
    {
        if (_aborted || !Enter()) return false;
        bool ok = ParseAssignment();
        Leave();
        return ok;
    }

    private bool ParseAssignment()
    {
        if (!ParseConditional()) return false;
        Gs2Token token = Peek();
        if (token.Kind == Gs2TokenKind.Operator && AssignmentOperators.Contains(token.Text)) { ++_index; return ParseExpression(); }
        return true;
    }

    private bool ParseConditional()
    {
        if (!ParseBinary(1)) return false;
        if (!IsOperator("?")) return true;
        ++_index;
        if (!ParseExpression()) return false;
        if (!ExpectOperator(":", "Expected ':' in the conditional expression")) return false;
        // A loop reads a chain of conditionals without growing the stack.
        while (true)
        {
            if (!ParseBinary(1)) return false;
            if (!IsOperator("?")) return true;
            ++_index;
            if (!ParseExpression()) return false;
            if (!ExpectOperator(":", "Expected ':' in the conditional expression")) return false;
        }
    }

    private static int LevelOf(Gs2Token token)
    {
        if (token.Kind == Gs2TokenKind.Keyword) return token.Text == "xor" ? 3 : token.Text == "in" ? 4 : 0;
        if (token.Kind != Gs2TokenKind.Operator) return 0;
        return token.Text switch
        {
            "||" => 1,
            "&&" => 2,
            "&" or "|" or "<<" or ">>" => 3,
            "==" or "!=" or "<>" => 4,
            "<" or "<=" or "=<" or ">" or ">=" or "=>" => 5,
            "@" => 6,
            "+" or "-" => 7,
            "*" or "/" or "%" or "^" => 8,
            _ => 0,
        };
    }

    private bool ParseBinary(int minimum)
    {
        if (!ParsePrefix()) return false;
        while (true)
        {
            Gs2Token token = Peek();
            int level = LevelOf(token);
            if (level == 0 || level < minimum) return true;
            if (_rangeDepth > 0 && token.Kind == Gs2TokenKind.Operator && token.Text == "|") return true;
            ++_index;
            if (token.Kind == Gs2TokenKind.Keyword && token.Text == "in")
            {
                if (!ParseRange()) return false;
                continue;
            }
            if (!ParseBinary(level + 1)) return false;
        }
    }

    private bool ParseRange()
    {
        if (IsOperator("|") || IsOperator("<"))
        {
            ++_index;
            ++_rangeDepth;
            bool ok = ParseBinary(1) && (!AcceptOperator(",") || ParseBinary(1));
            --_rangeDepth;
            if (!ok) return false;
            if (IsOperator("|") || IsOperator(">")) { ++_index; return true; }
            Error(Peek(), "Expected '|' or '>' to close the range");
            return false;
        }
        return ParseBinary(5);
    }

    private bool ParsePrefix()
    {
        if (_aborted || !Enter()) return false;
        bool ok;
        Gs2Token token = Peek();
        if (token.Kind == Gs2TokenKind.Operator && token.Text is "++" or "--" or "!" or "-" or "+" or "@" or "~") { ++_index; ok = ParsePrefix(); }
        else ok = ParsePostfix();
        Leave();
        return ok;
    }

    private bool ParsePostfix()
    {
        if (!ParsePrimary()) return false;
        while (true)
        {
            if (IsOperator("("))
            {
                ++_index;
                if (!ParseArguments(")")) return false;
            }
            else if (IsOperator("."))
            {
                ++_index;
                if (AcceptOperator("("))
                {
                    if (!ParseExpression() || !ExpectOperator(")", "Expected ')'")) return false;
                }
                else if (Peek().Kind is Gs2TokenKind.Identifier or Gs2TokenKind.Keyword or Gs2TokenKind.Number or Gs2TokenKind.Message) ++_index;
                else { Error(Peek(), "Expected a member name after '.'"); return false; }
            }
            else if (IsOperator("["))
            {
                ++_index;
                if (!ParseArguments("]")) return false;
            }
            else if (IsOperator("++") || IsOperator("--")) ++_index;
            else return true;
        }
    }

    private bool ParsePrimary()
    {
        Gs2Token token = Peek();
        switch (token.Kind)
        {
            case Gs2TokenKind.Number:
            case Gs2TokenKind.String:
            case Gs2TokenKind.Message:
            case Gs2TokenKind.Identifier:
                ++_index;
                return true;
            case Gs2TokenKind.Keyword:
            {
                string word = token.Text;
                if (word is "true" or "false" or "null" or "NULL") { ++_index; return true; }
                if (word is "int" or "float" && IsOperator("(", 1)) { ++_index; return true; }
                if (word == "function" && IsOperator("(", 1))
                {
                    _index += 2;
                    if (!ParseArguments(")")) return false;
                    ParseControlBody();
                    return true;
                }
                if (word == "new") return ParseNewExpression();
                if (word is "in" or "xor") { ++_index; return true; }
                Error(token, "Unexpected '" + word + "'");
                return false;
            }
            case Gs2TokenKind.Operator:
                if (token.Text == "(")
                {
                    ++_index;
                    if (!ParseExpression()) return false;
                    return ExpectOperator(")", "Expected ')'");
                }
                if (token.Text == "{") { ++_index; return ParseArguments("}"); }
                if (token.Text == "#") { ++_index; return true; }
                Error(token, "Unexpected '" + token.Text + "'");
                return false;
            default:
                ErrorAfterPrevious("Expected an expression");
                return false;
        }
    }

    private bool ParseNewExpression()
    {
        ++_index;
        if (IsOperator("["))
        {
            while (AcceptOperator("["))
            {
                if (!ParseExpression() || !ExpectOperator("]", "Expected ']'")) return false;
            }
            return true;
        }
        if (AcceptOperator("("))
        {
            if (!ParseExpression() || !ExpectOperator(")", "Expected ')'")) return false;
        }
        else if (Peek().Kind == Gs2TokenKind.Identifier) ++_index;
        else { Error(Peek(), "Expected a class name after 'new'"); return false; }
        if (!ExpectOperator("(", "Expected '(' after the class name")) return false;
        return ParseArguments(")");
    }
}
