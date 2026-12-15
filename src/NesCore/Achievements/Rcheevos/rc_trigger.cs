// C# port of rcheevos src/runtime/rc_trigger.c (MIT licence - see LICENSE-rcheevos.txt).
#nullable disable
#pragma warning disable CS8981 // lower-case type names mirror rcheevos
namespace NesCore.Achievements.Rcheevos;

public static partial class rc
{
    public static void rc_parse_trigger_internal(rc_trigger_t self, string s, ref int memaddr, rc_parse_state_t parse)
    {
        rc_condset_t last = null;
        int aux = memaddr;

        /* reset in case multiple triggers are parsed by the same parse_state */
        parse.measured_target = 0;
        parse.has_required_hits = 0;
        parse.measured_as_percent = 0;

        self.alternative = null;
        if (ch(s, aux) == 's' || ch(s, aux) == 'S')
        {
            self.requirement = null;
        }
        else
        {
            self.requirement = rc_parse_condset(s, ref aux, parse);

            if (parse.offset < 0)
                return;

            self.requirement.next = null;
        }

        while (ch(s, aux) == 's' || ch(s, aux) == 'S')
        {
            aux++;
            var condset = rc_parse_condset(s, ref aux, parse);

            if (parse.offset < 0)
                return;

            if (last == null) self.alternative = condset; else last.next = condset;
            last = condset;
        }

        if (last != null) last.next = null;
        memaddr = aux;

        self.measured_target = parse.measured_target;
        self.measured_value = parse.measured_target != 0 ? RC_MEASURED_UNKNOWN : 0;
        self.measured_as_percent = parse.measured_as_percent;
        self.state = RC_TRIGGER_STATE_WAITING;
        self.has_hits = 0;
        self.memrefs = null;
    }

    /// <summary>Parses a standalone trigger that owns its memrefs. Returns null on error (see rc_trigger_size for the code).</summary>
    public static rc_trigger_t rc_parse_trigger(string memaddr) => rc_parse_trigger(memaddr, out _);

    public static rc_trigger_t rc_parse_trigger(string memaddr, out int error)
    {
        error = RC_INVALID_MEMORY_OPERAND;
        if (memaddr == null)
            return null;

        var memrefs = new rc_memrefs_t();
        var parse = new rc_parse_state_t(memrefs);
        var trigger = new rc_trigger_t();
        int pos = 0;
        rc_parse_trigger_internal(trigger, memaddr, ref pos, parse);
        trigger.memrefs = memrefs;
        error = parse.offset;
        return (parse.offset >= 0) ? trigger : null;
    }

    /// <summary>rc_trigger_size: a positive number when the trigger parses, otherwise the error code.</summary>
    public static int rc_trigger_size(string memaddr)
    {
        var t = rc_parse_trigger(memaddr, out int error);
        return t != null ? 1 : error;
    }

    public static bool rc_trigger_state_active(int state)
    {
        switch (state)
        {
            case RC_TRIGGER_STATE_DISABLED:
            case RC_TRIGGER_STATE_INACTIVE:
            case RC_TRIGGER_STATE_TRIGGERED:
                return false;

            default:
                return true;
        }
    }

    static bool rc_condset_is_measured_from_hitcount(rc_condset_t condset, uint measured_value)
    {
        for (var condition = condset.conditions; condition != null; condition = condition.next)
        {
            if (condition.type == RC_CONDITION_MEASURED && condition.required_hits != 0 &&
                condition.current_hits == measured_value)
            {
                return true;
            }
        }

        return false;
    }

    static void rc_reset_trigger_hitcounts(rc_trigger_t self)
    {
        if (self.requirement != null)
            rc_reset_condset(self.requirement);

        for (var condset = self.alternative; condset != null; condset = condset.next)
            rc_reset_condset(condset);
    }

    static void rc_update_trigger_memrefs(rc_trigger_t self, rc_eval_state_t eval_state)
    {
        if (self.memrefs != null)
            rc_update_memref_values(self.memrefs, eval_state);
    }

    public static rc_memrefs_t rc_trigger_get_memrefs(rc_trigger_t self) => self.memrefs;

    public static int rc_test_trigger(rc_trigger_t self, rc_eval_state_t eval_state)
    {
        rc_typed_value_t measured_value = default;
        int measured_from_hits = 0;
        int ret;
        int is_paused;
        int is_primed;

        switch (self.state)
        {
            case RC_TRIGGER_STATE_TRIGGERED:
                /* previously triggered. do nothing - return INACTIVE so caller doesn't think it triggered again */
                return RC_TRIGGER_STATE_INACTIVE;

            case RC_TRIGGER_STATE_DISABLED:
                /* unsupported. do nothing - return INACTIVE */
                return RC_TRIGGER_STATE_INACTIVE;

            case RC_TRIGGER_STATE_INACTIVE:
                /* not yet active. update the memrefs so deltas are correct when it becomes active, then return INACTIVE */
                rc_update_trigger_memrefs(self, eval_state);
                return RC_TRIGGER_STATE_INACTIVE;

            default:
                break;
        }

        /* update the memory references */
        rc_update_trigger_memrefs(self, eval_state);

        /* reset the trigger processing state before processing the trigger.
         * condition processing state will be reset by test_condset. */
        eval_state.has_hits = 0;
        eval_state.was_reset = 0;
        eval_state.was_cond_reset = 0;

        /* process the trigger */
        measured_value.type = RC_VALUE_TYPE_NONE;

        if (self.requirement != null)
        {
            ret = rc_test_condset(self.requirement, eval_state);
            is_paused = eval_state.is_paused;
            is_primed = eval_state.is_primed;

            if (eval_state.measured_value.type != RC_VALUE_TYPE_NONE)
            {
                measured_value = eval_state.measured_value;
                measured_from_hits = eval_state.measured_from_hits;
            }
        }
        else
        {
            ret = 1;
            is_paused = 0;
            is_primed = 1;
        }

        var condset = self.alternative;
        if (condset != null)
        {
            int sub = 0;
            int sub_paused = 1;
            int sub_primed = 0;

            do
            {
                sub |= rc_test_condset(condset, eval_state);
                sub_paused &= eval_state.is_paused;
                sub_primed |= eval_state.is_primed;

                if (eval_state.measured_value.type != RC_VALUE_TYPE_NONE)
                {
                    /* if no previous Measured value was captured, or the new one is greater, keep the new one */
                    if (measured_value.type == RC_VALUE_TYPE_NONE ||
                        rc_typed_value_compare(eval_state.measured_value, measured_value, RC_OPERATOR_GT) != 0)
                    {
                        measured_value = eval_state.measured_value;
                        measured_from_hits = eval_state.measured_from_hits;
                    }
                }

                condset = condset.next;
            } while (condset != null);

            /* to trigger, the core must be true and at least one alt must be true */
            ret &= sub;
            is_primed &= sub_primed;

            /* if the core is not paused, all alts must be paused to count as a paused trigger */
            is_paused |= sub_paused;
        }

        if (is_paused != 0)
        {
            /* if the trigger is fully paused, ignore any updates to the measured value */
        }
        else if (measured_value.type == RC_VALUE_TYPE_NONE)
        {
            /* if a measured value was not captured, keep the old value (it's possible to pause
             * an alt that is generating the measured value without fully pausing the trigger) */
        }
        else
        {
            rc_typed_value_convert(ref measured_value, RC_VALUE_TYPE_UNSIGNED);
            self.measured_value = measured_value.value.u32;
        }

        /* if any ResetIf condition was true, reset the hit counts */
        if (eval_state.was_reset != 0)
        {
            /* if the measured value came from a hit count, reset it. do this before calling
             * rc_reset_trigger_hitcounts in case we need to call rc_condset_is_measured_from_hitcount */
            if (measured_from_hits != 0)
            {
                self.measured_value = 0;
            }
            else if (is_paused != 0 && self.measured_value != 0)
            {
                /* if the measured value is in a paused group, measured_from_hits won't have been set.
                 * attempt to determine if it should have been */
                if (self.requirement != null && self.requirement.is_paused != 0 &&
                    rc_condset_is_measured_from_hitcount(self.requirement, self.measured_value))
                {
                    self.measured_value = 0;
                }
                else
                {
                    for (condset = self.alternative; condset != null; condset = condset.next)
                    {
                        if (condset.is_paused != 0 && rc_condset_is_measured_from_hitcount(condset, self.measured_value))
                        {
                            self.measured_value = 0;
                            break;
                        }
                    }
                }
            }

            rc_reset_trigger_hitcounts(self);

            /* if there were hit counts to clear, return RESET, but don't change the state */
            if (self.has_hits != 0)
            {
                self.has_hits = 0;

                /* cannot be PRIMED while ResetIf is true */
                if (self.state == RC_TRIGGER_STATE_PRIMED)
                    self.state = RC_TRIGGER_STATE_ACTIVE;

                return RC_TRIGGER_STATE_RESET;
            }

            /* any hits that were tallied were just reset */
            eval_state.has_hits = 0;
            is_primed = 0;
        }
        else if (ret != 0)
        {
            /* if the state is WAITING and the trigger is ready to fire, ignore it and reset the hit counts */
            if (self.state == RC_TRIGGER_STATE_WAITING)
            {
                rc_reset_trigger(self);
                self.has_hits = 0;
                return RC_TRIGGER_STATE_WAITING;
            }

            /* trigger was triggered */
            self.state = RC_TRIGGER_STATE_TRIGGERED;
            return RC_TRIGGER_STATE_TRIGGERED;
        }

        /* did not trigger this frame - update the information we'll need for next time */
        self.has_hits = eval_state.has_hits;

        if (is_paused != 0)
        {
            self.state = RC_TRIGGER_STATE_PAUSED;
        }
        else if (is_primed != 0)
        {
            self.state = RC_TRIGGER_STATE_PRIMED;
        }
        else
        {
            self.state = RC_TRIGGER_STATE_ACTIVE;
        }

        /* if an individual condition was reset, notify the caller */
        if (eval_state.was_cond_reset != 0)
            return RC_TRIGGER_STATE_RESET;

        /* otherwise, just return the current state */
        return self.state;
    }

    public static void rc_reset_trigger(rc_trigger_t self)
    {
        if (self == null)
            return;

        rc_reset_trigger_hitcounts(self);

        self.state = RC_TRIGGER_STATE_WAITING;

        if (self.measured_target != 0)
            self.measured_value = RC_MEASURED_UNKNOWN;

        self.has_hits = 0;
    }

    public static rc_eval_state_t rc_init_eval_state(rc_read_memory_func_t read_memory, object ud) =>
        new rc_eval_state_t { read_memory = read_memory, read_memory_userdata = ud };
}
