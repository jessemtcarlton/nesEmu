// C# port of rcheevos src/runtime/rc_value.c (MIT licence - see LICENSE-rcheevos.txt).
#nullable disable
#pragma warning disable CS8981 // lower-case type names mirror rcheevos
using System.Text;

namespace NesCore.Achievements.Rcheevos;

public static partial class rc
{
    static bool rc_is_valid_variable_character(char c, bool is_first) => is_first ? isalpha(c) : isalnum(c);

    public static bool rc_value_get_variable_name(out string buffer, int buffer_size, string s, ref int memaddr)
    {
        int aux = memaddr;
        buffer = null;
        char c;

        if (buffer_size == 0)
            return false;

        if (!rc_is_valid_variable_character(c = ch(s, aux), true))
            return false;

        buffer_size--; /* leave space for terminator */
        var sb = new StringBuilder();
        do
        {
            if (sb.Length == buffer_size)
                break;

            sb.Append(c);
            c = ch(s, ++aux);
        } while (rc_is_valid_variable_character(c, false));

        buffer = sb.ToString();
        memaddr = aux;
        return true;
    }

    static void rc_parse_cond_value(rc_value_t self, string s, ref int memaddr, rc_parse_state_t parse)
    {
        rc_condset_t last = null;

        do
        {
            parse.measured_target = 0; /* passing is_value=1 should prevent any conflicts, but clear it out anyway */
            var condset = rc_parse_condset(s, ref memaddr, parse);
            if (parse.offset < 0)
                return;

            if (last == null) self.conditions = condset; else last.next = condset;
            last = condset;

            if (ch(s, memaddr) == 'S' || ch(s, memaddr) == 's')
            {
                /* alt groups not supported */
                parse.offset = RC_INVALID_VALUE_FLAG;
            }
            else if (parse.measured_target == 0)
            {
                parse.offset = RC_MISSING_VALUE_MEASURED;
            }
            else if (ch(s, memaddr) == '$')
            {
                /* maximum of */
                ++memaddr;
                continue;
            }

            break;
        } while (true);

        last.next = null;
    }

    static void rc_parse_legacy_value(rc_value_t self, string s, ref int memaddr, rc_parse_state_t parse)
    {
        const int buffer_capacity = 64;
        rc_condset_t last_clause = null;
        bool done;

        /* convert legacy format into condset */
        do
        {
            /* count the number of joiners and add one to determine the number of clauses.  */
            char buffer0 = 'A'; /* reset to AddSource */
            done = false;
            int num_measured_conditions = 1;
            int buffer_ptr = memaddr;
            do
            {
                switch (ch(s, buffer_ptr++))
                {
                    case '_': /* add next */
                        ++num_measured_conditions;
                        buffer0 = 'A'; /* reset to AddSource */
                        break;

                    case '*': /* multiply */
                        if (ch(s, buffer_ptr) == '-')
                        {
                            /* multiplication by a negative number will convert to SubSource */
                            ++buffer_ptr;
                            buffer0 = 'B';
                        }
                        break;

                    case '\0': /* end of string */
                    case '$': /* maximum of */
                    case ':': /* end of leaderboard clause */
                    case ')': /* end of rich presence macro */
                        done = true;
                        break;

                    default: /* assume everything else is valid - bad stuff will be filtered out later */
                        break;
                }
            } while (!done);

            /* if last condition is not AddSource, we'll need to add a dummy condition for the Measured */
            if (buffer0 != 'A')
                ++num_measured_conditions;

            var condset = new rc_condset_t();
            condset.num_measured_conditions = (ushort)num_measured_conditions;
            var block = new rc_condition_t[num_measured_conditions];
            condset.condition_block = block;
            int cond_index = 0;
            rc_condition_t cond = null;
            rc_condition_t last_cond = null;

            for (; ; ++memaddr)
            {
                var buffer = new StringBuilder(buffer_capacity);
                buffer.Append("A:"); /* reset to AddSource */

                /* extract the next clause */
                for (; ; ++memaddr)
                {
                    if (buffer.Length == buffer_capacity)
                    {
                        /* ran out of local buffer space for converting the condition */
                        parse.offset = RC_INVALID_VALUE;
                        return;
                    }

                    char c = ch(s, memaddr);
                    switch (c)
                    {
                        case '_': /* add next */
                            break;

                        case '$': /* maximum of */
                        case '\0': /* end of string */
                        case ':': /* end of leaderboard clause */
                        case ')': /* end of rich presence macro */
                            /* the last condition needs to be Measured - AddSource can be changed here,
                             * SubSource will be handled later */
                            if (buffer[0] == 'A')
                                buffer[0] = 'M';
                            break;

                        case '*':
                        {
                            buffer.Append('*');
                            int bp = memaddr + 1;
                            if (ch(s, bp) == '-')
                            {
                                buffer[0] = 'B'; /* change to SubSource */
                                ++memaddr; /* don't copy sign */
                                ++bp; /* ignore sign when doing floating point check */
                            }
                            else if (ch(s, bp) == '+')
                            {
                                ++bp; /* ignore sign when doing floating point check  */
                            }

                            /* if it looks like a floating point number, add the 'f' prefix */
                            while (isdigit(ch(s, bp)))
                                ++bp;
                            if (ch(s, bp) == '.')
                            {
                                if (buffer.Length == buffer_capacity)
                                {
                                    parse.offset = RC_INVALID_VALUE;
                                    return;
                                }
                                buffer.Append('f');
                            }
                            continue;
                        }

                        default:
                            buffer.Append(c);
                            continue;
                    }

                    break;
                }

                /* process the clause */
                cond = new rc_condition_t();
                string clause = buffer.ToString();
                int clause_pos = 0;
                rc_parse_condition_internal(cond, clause, ref clause_pos, parse);
                if (parse.offset < 0)
                    return;

                if (clause_pos < clause.Length)
                {
                    /* whatever we copied as a single condition was not fully consumed */
                    parse.offset = RC_INVALID_VALUE;
                    return;
                }

                if (cond.type == RC_CONDITION_MEASURED && !rc_operator_is_modifying(cond.oper))
                {
                    /* ignore non-modifying operator on measured clause. if it were parsed as an AddSource
                     * or SubSource, that would have already happened in rc_parse_condition_internal, and
                     * legacy formatted values are essentially a series of AddSources. */
                    cond.oper = RC_OPERATOR_NONE;
                }

                rc_condition_update_parse_state(cond, parse);

                block[cond_index++] = cond;
                if (last_cond == null) condset.conditions = cond; else last_cond.next = cond;
                last_cond = cond;

                if (ch(s, memaddr) != '_') /* add next */
                    break;
            }

            /* -- end of clause -- */

            /* clause must end in a Measured. if it doesn't, append one */
            if (cond.type != RC_CONDITION_MEASURED)
            {
                cond = new rc_condition_t();
                int p = 0;
                rc_parse_condition_internal(cond, "M:0", ref p, parse);
                block[cond_index++] = cond;
                last_cond.next = cond;
                last_cond = cond;
                rc_condition_update_parse_state(cond, parse);
            }

            last_cond.next = null;
            if (cond_index < block.Length)
            {
                Array.Resize(ref block, cond_index);
                condset.condition_block = block;
                condset.num_measured_conditions = (ushort)cond_index;
            }

            /* finalize clause */
            if (last_clause == null) self.conditions = condset; else last_clause.next = condset;
            last_clause = condset;

            if (ch(s, memaddr) != '$')
            {
                /* end of valid string */
                condset.next = null;
                break;
            }

            /* max of ($), start a new clause */
            ++memaddr;
        } while (true);
    }

    public static void rc_parse_value_internal(rc_value_t self, string s, ref int memaddr, rc_parse_state_t parse)
    {
        byte was_value = parse.is_value;
        parse.is_value = 1;

        /* if it starts with a condition flag (M: A: B: C:), parse the conditions */
        if (ch(s, memaddr) != '\0' && ch(s, memaddr + 1) == ':')
            rc_parse_cond_value(self, s, ref memaddr, parse);
        else
            rc_parse_legacy_value(self, s, ref memaddr, parse);

        if (parse.offset >= 0)
        {
            self.name = "(unnamed)";
            self.value.value = self.value.prior = 0;
            self.value.memref_type = RC_MEMREF_TYPE_VALUE;
            self.value.changed = 0;
            self.memrefs = null;

            for (var condition = self.conditions.conditions; condition != null; condition = condition.next)
            {
                if (condition.type == RC_CONDITION_MEASURED)
                {
                    if (rc_operand_is_float(condition.operand1))
                    {
                        self.value.size = RC_MEMSIZE_FLOAT;
                        self.value.type = RC_VALUE_TYPE_FLOAT;
                    }
                    else
                    {
                        self.value.size = RC_MEMSIZE_32_BITS;
                        self.value.type = RC_VALUE_TYPE_UNSIGNED;
                    }
                    break;
                }
            }
        }

        parse.is_value = was_value;
    }

    /// <summary>Parses a standalone value that owns its memrefs. Returns null on error.</summary>
    public static rc_value_t rc_parse_value(string memaddr) => rc_parse_value(memaddr, out _);

    public static rc_value_t rc_parse_value(string memaddr, out int error)
    {
        error = RC_INVALID_MEMORY_OPERAND;
        if (memaddr == null)
            return null;

        var memrefs = new rc_memrefs_t();
        var parse = new rc_parse_state_t(memrefs);
        var value = new rc_value_t();
        int pos = 0;
        rc_parse_value_internal(value, memaddr, ref pos, parse);
        value.memrefs = memrefs;
        error = parse.offset;
        return (parse.offset >= 0) ? value : null;
    }

    public static int rc_value_size(string memaddr)
    {
        var v = rc_parse_value(memaddr, out int error);
        return v != null ? 1 : error;
    }

    static void rc_update_value_memrefs(rc_value_t self, rc_eval_state_t eval_state)
    {
        if (self.memrefs != null)
            rc_update_memref_values(self.memrefs, eval_state);
    }

    public static rc_memrefs_t rc_value_get_memrefs(rc_value_t self) => self.memrefs;

    public static bool rc_evaluate_value_typed(rc_value_t self, ref rc_typed_value_t result, rc_eval_state_t eval_state)
    {
        bool valid = false;

        rc_update_value_memrefs(self, eval_state);

        /* reset the trigger processing state before processing the value.
         * condition processing state will be reset by test_condset. */
        eval_state.has_hits = 0;
        eval_state.was_reset = 0;
        eval_state.was_cond_reset = 0;

        result.value.i32 = 0;
        result.type = RC_VALUE_TYPE_SIGNED;

        for (var condset = self.conditions; condset != null; condset = condset.next)
        {
            rc_test_condset(condset, eval_state);

            if (condset.is_paused != 0)
                continue;

            if (eval_state.was_reset != 0)
            {
                /* if any ResetIf condition was true, reset the hit counts
                 * NOTE: ResetIf only affects the current condset when used in values!
                 */
                rc_reset_condset(condset);
            }

            if (eval_state.measured_value.type != RC_VALUE_TYPE_NONE)
            {
                if (!valid)
                {
                    /* capture the first valid measurement, which may be negative */
                    result = eval_state.measured_value;
                    valid = true;
                }
                else
                {
                    /* multiple condsets are currently only used for the MAX_OF operation.
                     * only keep the condset's value if it's higher than the current highest value.
                     */
                    if (rc_typed_value_compare(eval_state.measured_value, result, RC_OPERATOR_GT) != 0)
                        result = eval_state.measured_value;
                }
            }
        }

        return valid;
    }

    public static int rc_evaluate_value(rc_value_t self, rc_eval_state_t eval_state)
    {
        rc_typed_value_t result = default;
        bool valid = rc_evaluate_value_typed(self, ref result, eval_state);

        if (valid)
        {
            /* if not paused, store the value so that it's available when paused. */
            rc_typed_value_convert(ref result, RC_VALUE_TYPE_UNSIGNED);
            rc_update_memref_value(ref self.value, result.value.u32);
        }
        else
        {
            /* when paused, the Measured value will not be captured, use the last captured value. */
            result.value.u32 = self.value.value;
            result.type = RC_VALUE_TYPE_UNSIGNED;
        }

        rc_typed_value_convert(ref result, RC_VALUE_TYPE_SIGNED);
        return result.value.i32;
    }

    public static void rc_reset_value(rc_value_t self)
    {
        for (var condset = self.conditions; condset != null; condset = condset.next)
            rc_reset_condset(condset);

        self.value.value = self.value.prior = 0;
        self.value.changed = 0;
    }

    public static bool rc_value_from_hits(rc_value_t self)
    {
        for (var condset = self.conditions; condset != null; condset = condset.next)
        {
            for (var condition = condset.conditions; condition != null; condition = condition.next)
            {
                if (condition.type == RC_CONDITION_MEASURED)
                    return (condition.required_hits != 0);
            }
        }

        return false;
    }

    public static rc_value_t rc_alloc_variable(string s, int memaddr, int memaddr_len, rc_parse_state_t parse)
    {
        if (parse.variables == null)
            return null;

        rc_value_t last = null;
        for (var value = parse.variables.values; value != null; value = value.next)
        {
            if (name_equals(value.name, s, memaddr, memaddr_len))
                return value;
            last = value;
        }

        /* capture name before calling parse as parse will update memaddr pointer */
        string name = s.Substring(memaddr, memaddr_len);

        /* no match found, create a new entry */
        var created = new rc_value_t();
        created.value.size = RC_MEMSIZE_VARIABLE;
        created.next = null;

        /* the helper variable likely has a Measured condition. capture the current measured_target so we can restore it
         * after generating the variable so the variable's Measured target doesn't conflict with the rest of the trigger. */
        uint measured_target = parse.measured_target;
        rc_parse_value_internal(created, s, ref memaddr, parse);
        parse.measured_target = measured_target;

        /* store name after calling parse as parse will set name to (unnamed) */
        created.name = name;

        if (last == null) parse.variables.values = created; else last.next = created;
        return created;
    }

    public static int rc_count_values(rc_value_t values)
    {
        int count = 0;
        for (; values != null; values = values.next)
            ++count;

        return count;
    }

    public static void rc_update_values(rc_value_t values, rc_eval_state_t eval_state)
    {
        rc_typed_value_t result = default;

        for (var value = values; value != null; value = value.next)
        {
            if (rc_evaluate_value_typed(value, ref result, eval_state))
            {
                /* store the raw bytes and type to be restored by rc_typed_value_from_memref_value  */
                rc_update_memref_value(ref value.value, result.value.u32);
                value.value.type = result.type;
            }
        }
    }

    public static void rc_reset_values(rc_value_t values)
    {
        for (var value = values; value != null; value = value.next)
            rc_reset_value(value);
    }
}
