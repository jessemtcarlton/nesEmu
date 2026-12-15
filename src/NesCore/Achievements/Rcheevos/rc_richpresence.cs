// C# port of rcheevos src/runtime/rc_richpresence.c (MIT licence - see LICENSE-rcheevos.txt).
#nullable disable
#pragma warning disable CS8981 // lower-case type names mirror rcheevos
using System.Text;

namespace NesCore.Achievements.Rcheevos;

public static partial class rc
{
    /* special formats only used by rc_richpresence_display_part_t.display_type. must not overlap other RC_FORMAT values */
    const byte RC_FORMAT_RP_STRING = 101;
    const byte RC_FORMAT_RP_LOOKUP = 102;
    const byte RC_FORMAT_RP_UNKNOWN_MACRO = 103;
    const byte RC_FORMAT_RP_ASCIICHAR = 104;
    const byte RC_FORMAT_RP_UNICODECHAR = 105;

    static void rc_alloc_helper_variable_memref_value(rc_richpresence_display_part_t part, string s, int memaddr, int memaddr_len, rc_parse_state_t parse)
    {
        part.value.type = RC_OPERAND_NONE;

        /* if the expression can be represented as just a memory reference, do so */
        {
            // upstream: a preparse pass, then a parse into a scratch buffer that shares the primary memrefs
            var test = new rc_parse_state_t(parse.memrefs);
            var value = new rc_value_t();
            int test_memaddr = memaddr;
            int first_new_modified = parse.memrefs.modified_memrefs.Count;
            rc_parse_value_internal(value, s, ref test_memaddr, test);
            if (test.offset < 0)
            {
                parse.offset = test.offset;
                return;
            }

            /* rc_preparse_copy_memrefs / rc_preparse_sync_operand: a chain link with no memory behind it ({recall}
             * before anything was remembered) is an invalid memory operand */
            for (int i = first_new_modified; i < parse.memrefs.modified_memrefs.Count; i++)
            {
                var m = parse.memrefs.modified_memrefs[i];
                if (((rc_operand_is_memref(m.parent) || rc_operand_is_recall(m.parent)) && m.parent.value.memref == null) ||
                    ((rc_operand_is_memref(m.modifier) || rc_operand_is_recall(m.modifier)) && m.modifier.value.memref == null))
                {
                    parse.offset = RC_INVALID_MEMORY_OPERAND;
                    return;
                }
            }

            var condset = value.conditions;
            if (condset != null && condset.next == null)
            {
                /* single value - if it's a single Measured clause (including any AddSource/AddAddress helpers), we can
                 * simplify to a memref. If there are supporting clauses like MeasuredIf or ResetIf, we can't */
                if (condset.num_measured_conditions == 1 &&
                    condset.num_pause_conditions == 0 && condset.num_reset_conditions == 0 &&
                    condset.num_other_conditions == 0 && condset.num_hittarget_conditions == 0)
                {
                    for (var condition = condset.conditions; condition != null; condition = condition.next)
                    {
                        if (condition.type == RC_CONDITION_MEASURED && condition.required_hits == 0)
                        {
                            part.value = condition.operand1;
                            break;
                        }
                    }
                }
            }
        }

        /* could not express value with just a memory reference, create a helper variable */
        if (part.value.type == RC_OPERAND_NONE)
        {
            var value = rc_alloc_variable(s, memaddr, memaddr_len, parse);
            if (value != null)
            {
                part.value.value.memref = value;
                part.value.type = RC_OPERAND_ADDRESS;
                part.value.size = RC_MEMSIZE_32_BITS;
                part.value.memref_access_type = RC_OPERAND_ADDRESS;
            }
        }
    }

    /// <summary>Reads one line starting at <paramref name="line"/>; <paramref name="end"/> is the first character to ignore
    /// (comment / line ending). Returns the start of the next line.</summary>
    static int rc_parse_line(string s, int line, out int end, rc_parse_state_t parse)
    {
        int nextline;
        int endline;

        /* get a single line */
        nextline = line;
        while (ch(s, nextline) != '\0' && ch(s, nextline) != '\n')
            ++nextline;

        /* if a trailing comment marker (//) exists, the line stops there */
        endline = line;
        while (endline < nextline && (ch(s, endline) != '/' || ch(s, endline + 1) != '/' || (endline > line && ch(s, endline - 1) == '\\')))
            ++endline;

        if (endline == nextline)
        {
            /* trailing whitespace on a line without a comment marker may be significant, just remove the line ending */
            if (endline > line && ch(s, endline - 1) == '\r')
                --endline;
        }
        else
        {
            /* remove trailing whitespace before the comment marker */
            while (endline > line && isspace(ch(s, endline - 1)))
                --endline;
        }

        /* point end at the first character to ignore, it makes subtraction for length easier */
        end = endline;

        /* tally the line */
        ++parse.lines_read;

        /* skip the newline character so we're pointing at the next line */
        if (ch(s, nextline) == '\n')
            ++nextline;

        return nextline;
    }

    static readonly (string name, byte display_type)[] builtin_macros = {
        ("Number", RC_FORMAT_VALUE),
        ("Score", RC_FORMAT_SCORE),
        ("Centiseconds", RC_FORMAT_CENTISECS),
        ("Seconds", RC_FORMAT_SECONDS),
        ("Minutes", RC_FORMAT_MINUTES),
        ("SecondsAsMinutes", RC_FORMAT_SECONDS_AS_MINUTES),
        ("ASCIIChar", RC_FORMAT_RP_ASCIICHAR),
        ("UnicodeChar", RC_FORMAT_RP_UNICODECHAR),
        ("Float1", RC_FORMAT_FLOAT1),
        ("Float2", RC_FORMAT_FLOAT2),
        ("Float3", RC_FORMAT_FLOAT3),
        ("Float4", RC_FORMAT_FLOAT4),
        ("Float5", RC_FORMAT_FLOAT5),
        ("Float6", RC_FORMAT_FLOAT6),
        ("Fixed1", RC_FORMAT_FIXED1),
        ("Fixed2", RC_FORMAT_FIXED2),
        ("Fixed3", RC_FORMAT_FIXED3),
        ("Unsigned", RC_FORMAT_UNSIGNED_VALUE),
        ("Unformatted", RC_FORMAT_UNFORMATTED),
    };

    static string rc_unescape(string text)
    {
        /* remove backslashes used for escaping */
        int i = text.IndexOf('\\');
        if (i < 0) return text;
        var sb = new StringBuilder(text.Length);
        sb.Append(text, 0, i);
        int ini = i + 1;
        while (ini < text.Length)
        {
            sb.Append(text[ini++]);
            if (ini < text.Length && text[ini] == '\\')
                ++ini;
        }
        return sb.ToString();
    }

    static rc_richpresence_display_t rc_parse_richpresence_display_internal(string s, int line, int endline, rc_parse_state_t parse, rc_richpresence_lookup_t first_lookup)
    {
        rc_richpresence_display_t self;
        rc_richpresence_display_part_t part, last = null;
        rc_richpresence_lookup_t lookup;
        int ptr;
        int @in;

        if (endline - line < 1)
        {
            parse.offset = RC_MISSING_DISPLAY_STRING;
            return null;
        }

        self = new rc_richpresence_display_t();

        /* break the string up on macros: text @macro() moretext */
        do
        {
            ptr = line;
            while (ptr < endline)
            {
                if (ch(s, ptr) == '@' && (ptr == line || ch(s, ptr - 1) != '\\')) /* ignore escaped @s */
                    break;

                ++ptr;
            }

            if (ptr > line)
            {
                part = new rc_richpresence_display_part_t();
                if (last == null) self.display = part; else last.next = part;
                last = part;

                /* handle string part */
                part.display_type = RC_FORMAT_RP_STRING;
                part.text = rc_unescape(s.Substring(line, ptr - line));
            }

            if (ch(s, ptr) == '@' && ptr < endline)
            {
                /* handle macro part */
                int macro_len;
                line = ++ptr;
                while (ptr < endline && ch(s, ptr) != '(')
                    ++ptr;

                if (ptr == endline)
                {
                    parse.offset = RC_MISSING_VALUE;
                    return null;
                }

                macro_len = ptr - line;

                part = new rc_richpresence_display_part_t();
                if (last == null) self.display = part; else last.next = part;
                last = part;

                part.display_type = RC_FORMAT_RP_UNKNOWN_MACRO;

                /* find the lookup and hook it up */
                lookup = first_lookup;
                while (lookup != null)
                {
                    if (name_equals(lookup.name, s, line, macro_len))
                    {
                        part.text = lookup.name;
                        part.lookup = lookup;
                        part.display_type = lookup.format;
                        break;
                    }

                    lookup = lookup.next;
                }

                if (lookup == null)
                {
                    foreach (var (name, display_type) in builtin_macros)
                    {
                        if (name_equals(name, s, line, macro_len))
                        {
                            part.text = name;
                            part.lookup = null;
                            part.display_type = display_type;
                            break;
                        }
                    }
                }

                /* find the closing parenthesis */
                @in = line;
                line = ++ptr;
                while (ptr < endline && ch(s, ptr) != ')')
                    ++ptr;

                if (ch(s, ptr) != ')' || ptr >= endline)
                {
                    /* non-terminated macro, dump the macro and the remaining portion of the line */
                    --@in; /* already skipped over @ */
                    part.display_type = RC_FORMAT_RP_STRING;
                    part.text = s.Substring(@in, ptr - @in);
                }
                else if (part.display_type != RC_FORMAT_RP_UNKNOWN_MACRO)
                {
                    rc_alloc_helper_variable_memref_value(part, s, line, ptr - line, parse);
                    if (parse.offset < 0)
                        return null;

                    ++ptr;
                }
                else
                {
                    /* assert: the allocated string is going to be smaller than the memory used for the parameter of the macro */
                    ++ptr;
                    part.text = s.Substring(@in, ptr - @in);
                }
            }

            line = ptr;
        } while (line < endline);

        if (last != null) last.next = null;
        return self;
    }

    static void rc_rebalance_richpresence_lookup_rebuild(out rc_richpresence_lookup_item_t root,
        List<rc_richpresence_lookup_item_t> items, int first, int last)
    {
        int mid = (first + last) / 2;
        var item = items[mid];
        root = item;

        if (mid == first)
            item.left = null;
        else
            rc_rebalance_richpresence_lookup_rebuild(out item.left, items, first, mid - 1);

        if (mid == last)
            item.right = null;
        else
            rc_rebalance_richpresence_lookup_rebuild(out item.right, items, mid + 1, last);
    }

    static void rc_insert_richpresence_lookup_item(List<rc_richpresence_lookup_item_t> builder,
      uint first, uint last, string s, int label, int label_len, rc_parse_state_t parse)
    {
        int insert = builder.Count;
        rc_richpresence_lookup_item_t item;

        /* Most lookups are listed in value order, so start scanning for the insert location at the end of the list. */
        while (insert > 0)
        {
            item = builder[--insert];
            if (first > item.last)
            {
                if (first == item.last + 1 && name_equals(item.label, s, label, label_len))
                {
                    /* This item extends the scan item to the right. */
                    item.last = last;
                    return;
                }

                /* New item is after the scan item. */
                ++insert;
                break;
            }
            else if (last < item.first)
            {
                if (last == item.first - 1 && name_equals(item.label, s, label, label_len))
                {
                    /* This item extends the scan item to the left. */
                    item.first = first;
                    return;
                }
            }
            else
            {
                /* New item is encapsulated by the scan item. */
                parse.offset = RC_DUPLICATED_VALUE;
                return;
            }
        }

        item = new rc_richpresence_lookup_item_t
        {
            first = first,
            last = last,
            label = s.Substring(label, label_len),
        };

        /* Insert the new item and update the end of the array. */
        builder.Insert(insert, item);
    }

    static int rc_parse_richpresence_lookup(rc_richpresence_lookup_t lookup, string s, int nextline, rc_parse_state_t parse)
    {
        int line;
        int endline;
        int label;
        int endptr;
        uint first, last;
        int nbase;
        var builder = new List<rc_richpresence_lookup_item_t>();

        do
        {
            line = nextline;

            nextline = rc_parse_line(s, line, out endline, parse);

            if (endline - line < 2)
            {
                /* ignore full line comments inside a lookup */
                if (ch(s, line) == '/' && ch(s, line + 1) == '/')
                    continue;

                /* empty line indicates end of lookup */
                if (builder.Count > 0)
                    rc_rebalance_richpresence_lookup_rebuild(out lookup.root, builder, 0, builder.Count - 1);
                break;
            }

            /* "*=XXX" specifies default label if lookup does not provide a mapping for the value */
            if (ch(s, line) == '*' && ch(s, line + 1) == '=')
            {
                line += 2;
                lookup.default_label = s.Substring(line, endline - line);
                continue;
            }

            label = line;
            while (label < endline && ch(s, label) != '=')
                ++label;

            if (label == endline)
            {
                parse.offset = RC_MISSING_VALUE;
                break;
            }
            ++label;

            do
            {
                /* get the value for the mapping */
                if (ch(s, line) == '0' && ch(s, line + 1) == 'x')
                {
                    line += 2;
                    nbase = 16;
                }
                else
                {
                    nbase = 10;
                }

                first = (uint)strtoul(s, line, out endptr, nbase);

                /* check for a range */
                if (ch(s, endptr) != '-')
                {
                    /* no range, just set last to first */
                    last = first;
                }
                else
                {
                    /* range, get last value */
                    line = endptr + 1;

                    if (ch(s, line) == '0' && ch(s, line + 1) == 'x')
                    {
                        line += 2;
                        nbase = 16;
                    }
                    else
                    {
                        nbase = 10;
                    }

                    last = (uint)strtoul(s, line, out endptr, nbase);
                }

                /* ignore spaces after the number - was previously ignored as string was split on equals */
                while (ch(s, endptr) == ' ')
                    ++endptr;

                /* if we've found the equal sign, this is the last item */
                if (ch(s, endptr) == '=')
                {
                    rc_insert_richpresence_lookup_item(builder, first, last, s, label, endline - label, parse);
                    break;
                }

                /* otherwise, if it's not a comma, it's an error */
                if (ch(s, endptr) != ',')
                {
                    parse.offset = RC_INVALID_CONST_OPERAND;
                    break;
                }

                /* insert the current item and continue scanning the next one */
                rc_insert_richpresence_lookup_item(builder, first, last, s, label, endline - label, parse);
                if (parse.offset < 0)
                    break;

                line = endptr + 1;
            } while (line < endline);

        } while (parse.offset >= 0);

        return nextline;
    }

    static bool starts_with_at(string s, int pos, string prefix) =>
        pos + prefix.Length <= s.Length && string.CompareOrdinal(s, pos, prefix, 0, prefix.Length) == 0;

    public static void rc_parse_richpresence_internal(rc_richpresence_t self, string script, rc_parse_state_t parse)
    {
        rc_richpresence_lookup_t firstlookup = null, lastlookup = null;
        rc_richpresence_lookup_t lookup;
        rc_trigger_t trigger;
        int display = -1;
        int line;
        int nextline;
        int endline;
        int ptr;
        bool hasdisplay = false;
        int display_line = 0;
        string s = script;

        self.values = null;

        /* special case for empty script to return 1 line read */
        if (s.Length == 0)
        {
            parse.lines_read = 1;
            parse.offset = RC_MISSING_DISPLAY_STRING;
            return;
        }

        /* first pass: process macro initializers */
        line = 0;
        while (ch(s, line) != '\0')
        {
            nextline = rc_parse_line(s, line, out endline, parse);
            if (starts_with_at(s, line, "Lookup:"))
            {
                line += 7;

                lookup = new rc_richpresence_lookup_t
                {
                    name = s.Substring(line, endline - line),
                    format = RC_FORMAT_RP_LOOKUP,
                    root = null,
                    default_label = "",
                };
                if (lastlookup == null) firstlookup = lookup; else lastlookup.next = lookup;
                lastlookup = lookup;

                nextline = rc_parse_richpresence_lookup(lookup, s, nextline, parse);
                if (parse.offset < 0)
                    return;

            }
            else if (starts_with_at(s, line, "Format:"))
            {
                line += 7;
                if (endline - line == 11 && starts_with_at(s, line, "Unformatted"))
                {
                    /* for backwards compatibility with the comma rollout, we allow old scripts
                     * to define an Unformatted type mapped to VALUE, and new versions will ignore
                     * the definition and use the built-in macro. skip the next line (FormatType=) */
                    line = rc_parse_line(s, nextline, out endline, parse);
                    continue;
                }

                lookup = new rc_richpresence_lookup_t
                {
                    name = s.Substring(line, endline - line),
                    root = null,
                    default_label = "",
                };
                if (lastlookup == null) firstlookup = lookup; else lastlookup.next = lookup;
                lastlookup = lookup;

                line = nextline;
                nextline = rc_parse_line(s, line, out endline, parse);
                if (starts_with_at(s, line, "FormatType="))
                {
                    line += 11;

                    int chars = endline - line;
                    if (chars > 63)
                        chars = 63;
                    lookup.format = rc_parse_format(s.Substring(line, Math.Max(0, chars)));
                }
                else
                {
                    lookup.format = RC_FORMAT_VALUE;
                }
            }
            else if (starts_with_at(s, line, "Display:"))
            {
                display = nextline;
                display_line = parse.lines_read;

                /* scan as long as we find conditional lines or full line comments */
                do
                {
                    line = nextline;
                    nextline = rc_parse_line(s, line, out endline, parse);
                } while (ch(s, line) == '?' || (ch(s, line) == '/' && ch(s, line + 1) == '/'));
            }

            line = nextline;
        }

        if (lastlookup != null) lastlookup.next = null;
        self.first_lookup = firstlookup;

        rc_richpresence_display_t lastdisplay = null;
        self.first_display = null;

        /* second pass, process display string*/
        if (display >= 0)
        {
            /* point the parser back at the display strings */
            int lines_read = parse.lines_read;
            parse.lines_read = display_line;
            line = display;

            nextline = rc_parse_line(s, line, out endline, parse);

            do
            {
                if (ch(s, line) == '?')
                {
                    /* conditional display: ?trigger?string */
                    ptr = ++line;
                    while (ptr < endline && ch(s, ptr) != '?')
                        ++ptr;

                    if (ptr < endline)
                    {
                        var d = rc_parse_richpresence_display_internal(s, ptr + 1, endline, parse, firstlookup);
                        if (parse.offset < 0)
                            return;
                        trigger = d.trigger;
                        rc_parse_trigger_internal(trigger, s, ref line, parse);
                        if (parse.offset < 0)
                            return;
                        if (line != ptr)
                        {
                            /* incomplete read */
                            parse.offset = RC_INVALID_OPERATOR;
                            return;
                        }

                        d.has_required_hits = parse.has_required_hits;

                        if (lastdisplay == null) self.first_display = d; else lastdisplay.next = d;
                        lastdisplay = d;
                    }
                }
                else if (ch(s, line) != '/' || ch(s, line + 1) != '/')
                {
                    break;
                }

                line = nextline;
                nextline = rc_parse_line(s, line, out endline, parse);
            } while (true);

            /* non-conditional display: string */
            var nd = rc_parse_richpresence_display_internal(s, line, endline, parse, firstlookup);
            if (nd != null)
            {
                hasdisplay = true;
                if (lastdisplay == null) self.first_display = nd; else lastdisplay.next = nd;
                lastdisplay = nd;

                /* restore the parser state */
                parse.lines_read = lines_read;
            }
            else
            {
                /* this should only happen if the line is blank.
                 * expect parse->offset to be RC_MISSING_DISPLAY_STRING and leave parse->lines_read
                 * on the current line for error tracking. */
            }
        }

        /* finalize */
        if (lastdisplay != null) lastdisplay.next = null;
        self.memrefs = null;

        if (!hasdisplay && parse.offset >= 0)
            parse.offset = RC_MISSING_DISPLAY_STRING;
    }

    /// <summary>Parses a standalone rich presence script that owns its memrefs. Returns null on error.</summary>
    public static rc_richpresence_t rc_parse_richpresence(string script) => rc_parse_richpresence(script, out _, out _);

    public static rc_richpresence_t rc_parse_richpresence(string script, out int error, out int lines_read)
    {
        error = RC_MISSING_DISPLAY_STRING;
        lines_read = 0;
        if (script == null)
            return null;

        var memrefs = new rc_memrefs_t();
        var parse = new rc_parse_state_t(memrefs);
        var richpresence = new rc_richpresence_t();
        parse.variables = richpresence;
        rc_parse_richpresence_internal(richpresence, script, parse);
        richpresence.memrefs = memrefs;
        error = parse.offset;
        lines_read = parse.lines_read;
        return (parse.offset >= 0) ? richpresence : null;
    }

    public static int rc_richpresence_size_lines(string script, out int lines_read)
    {
        var rp = rc_parse_richpresence(script, out int error, out lines_read);
        return rp != null ? 1 : error;
    }

    public static int rc_richpresence_size(string script) => rc_richpresence_size_lines(script, out _);

    static void rc_update_richpresence_memrefs(rc_richpresence_t self, rc_eval_state_t eval_state)
    {
        if (self.memrefs != null)
            rc_update_memref_values(self.memrefs, eval_state);
    }

    public static rc_memrefs_t rc_richpresence_get_memrefs(rc_richpresence_t self) => self.memrefs;

    public static void rc_update_richpresence(rc_richpresence_t richpresence, rc_eval_state_t eval_state)
    {
        rc_update_richpresence_memrefs(richpresence, eval_state);
        rc_update_values(richpresence.values, eval_state);

        for (var display = richpresence.first_display; display != null; display = display.next)
        {
            if (display.has_required_hits != 0)
            {
                display.trigger.state = RC_TRIGGER_STATE_ACTIVE;
                rc_test_trigger(display.trigger, eval_state);
            }
        }
    }

    static string rc_evaluate_richpresence_display(rc_richpresence_display_part_t part)
    {
        rc_typed_value_t value = default;
        var output = new StringBuilder();

        while (part != null)
        {
            switch (part.display_type)
            {
                case RC_FORMAT_RP_STRING:
                    output.Append(part.text);
                    break;

                case RC_FORMAT_RP_LOOKUP:
                {
                    rc_evaluate_operand(ref value, part.value, null);
                    rc_typed_value_convert(ref value, RC_VALUE_TYPE_UNSIGNED);

                    string text = part.lookup.default_label;
                    var item = part.lookup.root;
                    while (item != null)
                    {
                        if (value.value.u32 > item.last)
                        {
                            item = item.right;
                        }
                        else if (value.value.u32 < item.first)
                        {
                            item = item.left;
                        }
                        else
                        {
                            text = item.label;
                            break;
                        }
                    }

                    output.Append(text);
                    break;
                }

                case RC_FORMAT_RP_ASCIICHAR:
                {
                    int chars = 0;
                    value.type = RC_VALUE_TYPE_UNSIGNED;

                    do
                    {
                        rc_evaluate_operand(ref value, part.value, null);
                        if (value.value.u32 == 0)
                        {
                            /* null terminator - skip over remaining character macros */
                            while (part.next != null && part.next.display_type == RC_FORMAT_RP_ASCIICHAR)
                                part = part.next;
                            break;
                        }

                        if (value.value.u32 < 32 || value.value.u32 >= 127)
                            value.value.u32 = '?';

                        output.Append((char)value.value.u32);
                        chars++;
                        if (chars == 255 || part.next == null || part.next.display_type != RC_FORMAT_RP_ASCIICHAR)
                            break;

                        part = part.next;
                    } while (true);
                    break;
                }

                case RC_FORMAT_RP_UNICODECHAR:
                {
                    int chars = 0; /* UTF-8 bytes, as upstream's 256-byte buffer */
                    value.type = RC_VALUE_TYPE_UNSIGNED;

                    do
                    {
                        rc_evaluate_operand(ref value, part.value, null);
                        if (value.value.u32 == 0)
                        {
                            /* null terminator - skip over remaining character macros */
                            while (part.next != null && part.next.display_type == RC_FORMAT_RP_UNICODECHAR)
                                part = part.next;
                            break;
                        }

                        if (value.value.u32 < 32 || value.value.u32 > 65535)
                            value.value.u32 = 0xFFFD; /* unicode replacement char */

                        if (value.value.u32 < 0x80)
                            chars += 1;
                        else if (value.value.u32 < 0x0800)
                            chars += 2;
                        else
                        {
                            /* surrogate pair not supported, convert to replacement char */
                            if (value.value.u32 >= 0xD800 && value.value.u32 < 0xE000)
                                value.value.u32 = 0xFFFD;
                            chars += 3;
                        }
                        output.Append((char)value.value.u32);

                        if (chars >= 256 - 3 || part.next == null || part.next.display_type != RC_FORMAT_RP_UNICODECHAR)
                            break;

                        part = part.next;
                    } while (true);
                    break;
                }

                case RC_FORMAT_RP_UNKNOWN_MACRO:
                {
                    string text = "[Unknown macro]" + part.text;
                    if (text.Length > 255) /* In case the user tried to name their macro something huge. */
                        text = text.Substring(0, 255);
                    output.Append(text);
                    break;
                }

                default:
                    rc_evaluate_operand(ref value, part.value, null);
                    output.Append(rc_format_typed_value(value, part.display_type));
                    break;
            }

            part = part.next;
        }

        return output.ToString();
    }

    /// <summary>Gets the current display string (does not update the values; see rc_evaluate_richpresence).</summary>
    public static string rc_get_richpresence_display_string(rc_richpresence_t richpresence, rc_eval_state_t eval_state)
    {
        for (var display = richpresence.first_display; display != null; display = display.next)
        {
            /* if we've reached the end of the condition list, process it */
            if (display.next == null)
                return rc_evaluate_richpresence_display(display.display);

            /* triggers with required hits will be updated in rc_update_richpresence */
            if (display.has_required_hits == 0)
            {
                display.trigger.state = RC_TRIGGER_STATE_ACTIVE;
                rc_test_trigger(display.trigger, eval_state);
            }

            /* if we've found a valid condition, process it */
            if (display.trigger.state == RC_TRIGGER_STATE_TRIGGERED)
                return rc_evaluate_richpresence_display(display.display);
        }

        return "";
    }

    public static string rc_evaluate_richpresence(rc_richpresence_t richpresence, rc_eval_state_t eval_state)
    {
        rc_update_richpresence(richpresence, eval_state);
        return rc_get_richpresence_display_string(richpresence, eval_state);
    }

    /// <summary>snprintf-style variant (upstream signature): writes at most buffer_size-1 chars; returns the full length.</summary>
    public static int rc_evaluate_richpresence(rc_richpresence_t richpresence, char[] buffer, int buffer_size, rc_eval_state_t eval_state)
        => copy_c_string(rc_evaluate_richpresence(richpresence, eval_state), buffer, buffer_size);

    public static void rc_reset_richpresence_triggers(rc_richpresence_t self)
    {
        for (var display = self.first_display; display != null; display = display.next)
            rc_reset_trigger(display.trigger);
    }

    public static void rc_reset_richpresence(rc_richpresence_t self)
    {
        rc_reset_richpresence_triggers(self);
        rc_reset_values(self.values);
    }
}
