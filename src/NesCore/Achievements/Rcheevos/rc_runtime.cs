// C# port of rcheevos src/runtime/rc_runtime.c (MIT licence - see LICENSE-rcheevos.txt).
// Progress serialization (rc_runtime_progress.c) is not ported: the frontend resets the runtime on state loads instead.
#nullable disable
#pragma warning disable CS8981 // lower-case type names mirror rcheevos
using System.Security.Cryptography;
using System.Text;

namespace NesCore.Achievements.Rcheevos;

public sealed class rc_runtime_trigger_t
{
    public uint id;
    public rc_trigger_t trigger;
    /* the parsed trigger kept while deactivated (C keeps the buffer) */
    public rc_trigger_t buffer;
    public rc_memref_t invalid_memref;
    public byte[] md5;
}

public sealed class rc_runtime_lboard_t
{
    public uint id;
    public int value;
    public rc_lboard_t lboard;
    public rc_lboard_t buffer;
    public rc_memref_t invalid_memref;
    public byte[] md5;
}

public sealed class rc_runtime_richpresence_t
{
    public rc_richpresence_t richpresence;
    public byte[] md5;
}

public struct rc_runtime_event_t
{
    public uint id;
    public int value;
    public byte type;
}

public delegate void rc_runtime_event_handler_t(in rc_runtime_event_t runtime_event);

public sealed class rc_runtime_t
{
    public readonly List<rc_runtime_trigger_t> triggers = new();
    public readonly List<rc_runtime_lboard_t> lboards = new();
    public rc_runtime_richpresence_t richpresence;
    public readonly rc_memrefs_t memrefs = new();

    public int trigger_count => triggers.Count;
    public int lboard_count => lboards.Count;
}

public static partial class rc
{
    public static byte[] rc_runtime_checksum(string memaddr) => MD5.HashData(Encoding.UTF8.GetBytes(memaddr));

    static void rc_runtime_deactivate_trigger_by_index(rc_runtime_t self, int index)
    {
        /* free the trigger, then replace it with the last trigger */
        int last = self.triggers.Count - 1;
        if (last > index)
            self.triggers[index] = self.triggers[last];
        self.triggers.RemoveAt(last);
    }

    public static void rc_runtime_deactivate_achievement(rc_runtime_t self, uint id)
    {
        for (int i = 0; i < self.triggers.Count; ++i)
        {
            if (self.triggers[i].id == id && self.triggers[i].trigger != null)
                rc_runtime_deactivate_trigger_by_index(self, i);
        }
    }

    public static int rc_runtime_activate_achievement(rc_runtime_t self, uint id, string memaddr)
    {
        if (memaddr == null)
            return RC_INVALID_MEMORY_OPERAND;

        byte[] md5 = rc_runtime_checksum(memaddr);

        /* check to see if the id is already registered with an active trigger */
        for (int i = 0; i < self.triggers.Count; ++i)
        {
            if (self.triggers[i].id == id && self.triggers[i].trigger != null)
            {
                if (self.triggers[i].md5.AsSpan().SequenceEqual(md5))
                {
                    /* if the checksum hasn't changed, we can reuse the existing item */
                    rc_reset_trigger(self.triggers[i].trigger);
                    return RC_OK;
                }

                /* checksum has changed, deactivate the the item */
                rc_runtime_deactivate_trigger_by_index(self, i);

                /* assume that only one trigger is active per id, so having found that, just stop scanning. */
                break;
            }
        }

        /* check to see if a disabled trigger for the specific id matches the trigger being registered */
        for (int i = 0; i < self.triggers.Count; ++i)
        {
            if (self.triggers[i].id == id && self.triggers[i].md5.AsSpan().SequenceEqual(md5))
            {
                /* retrieve the trigger pointer from the buffer */
                self.triggers[i].trigger = self.triggers[i].buffer;
                rc_reset_trigger(self.triggers[i].trigger);
                return RC_OK;
            }
        }

        /* item has not been previously registered: parse it using the communal memrefs pool */
        var parse = new rc_parse_state_t(self.memrefs);
        var trigger = new rc_trigger_t();
        int pos = 0;
        rc_parse_trigger_internal(trigger, memaddr, ref pos, parse);
        if (parse.offset < 0)
            return parse.offset;

        /* assign the new trigger */
        self.triggers.Add(new rc_runtime_trigger_t
        {
            id = id,
            trigger = trigger,
            buffer = trigger,
            invalid_memref = null,
            md5 = md5,
        });

        /* reset it, and return it */
        rc_reset_trigger(trigger);
        return RC_OK;
    }

    public static rc_trigger_t rc_runtime_get_achievement(rc_runtime_t self, uint id)
    {
        foreach (var t in self.triggers)
        {
            if (t.id == id && t.trigger != null)
                return t.trigger;
        }

        return null;
    }

    public static bool rc_runtime_get_achievement_measured(rc_runtime_t runtime, uint id, out uint measured_value, out uint measured_target)
    {
        var trigger = rc_runtime_get_achievement(runtime, id);

        if (trigger == null)
        {
            measured_value = measured_target = 0;
            return false;
        }

        if (rc_trigger_state_active(trigger.state))
        {
            measured_value = (trigger.measured_value == RC_MEASURED_UNKNOWN) ? 0 : trigger.measured_value;
            measured_target = trigger.measured_target;
        }
        else
        {
            /* don't report measured information for inactive triggers */
            measured_value = measured_target = 0;
        }

        return true;
    }

    public static string rc_runtime_format_achievement_measured(rc_runtime_t runtime, uint id)
    {
        var trigger = rc_runtime_get_achievement(runtime, id);

        if (trigger == null || /* no trigger */
            trigger.measured_target == 0 || /* not measured */
            !rc_trigger_state_active(trigger.state))
        { /* don't report measured value for inactive triggers */
            return "";
        }

        /* cap the value at the target so we can count past the target: "107 >= 100" */
        uint value = (trigger.measured_value == RC_MEASURED_UNKNOWN) ? 0 : trigger.measured_value;
        if (value > trigger.measured_target)
            value = trigger.measured_target;

        if (trigger.measured_as_percent != 0)
        {
            uint percent = (uint)(((ulong)value * 100) / trigger.measured_target);
            return percent + "%";
        }

        return value + "/" + trigger.measured_target;
    }

    static void rc_runtime_deactivate_lboard_by_index(rc_runtime_t self, int index)
    {
        int last = self.lboards.Count - 1;
        if (last > index)
            self.lboards[index] = self.lboards[last];
        self.lboards.RemoveAt(last);
    }

    public static void rc_runtime_deactivate_lboard(rc_runtime_t self, uint id)
    {
        for (int i = 0; i < self.lboards.Count; ++i)
        {
            if (self.lboards[i].id == id && self.lboards[i].lboard != null)
                rc_runtime_deactivate_lboard_by_index(self, i);
        }
    }

    public static int rc_runtime_activate_lboard(rc_runtime_t self, uint id, string memaddr)
    {
        if (memaddr == null)
            return RC_INVALID_MEMORY_OPERAND;

        byte[] md5 = rc_runtime_checksum(memaddr);

        /* check to see if the id is already registered with an active lboard */
        for (int i = 0; i < self.lboards.Count; ++i)
        {
            if (self.lboards[i].id == id && self.lboards[i].lboard != null)
            {
                if (self.lboards[i].md5.AsSpan().SequenceEqual(md5))
                {
                    /* if the checksum hasn't changed, we can reuse the existing item */
                    rc_reset_lboard(self.lboards[i].lboard);
                    return RC_OK;
                }

                /* checksum has changed, deactivate the the item */
                rc_runtime_deactivate_lboard_by_index(self, i);
                break;
            }
        }

        /* check to see if a disabled lboard for the specific id matches the lboard being registered */
        for (int i = 0; i < self.lboards.Count; ++i)
        {
            if (self.lboards[i].id == id && self.lboards[i].md5.AsSpan().SequenceEqual(md5))
            {
                self.lboards[i].lboard = self.lboards[i].buffer;
                rc_reset_lboard(self.lboards[i].lboard);
                return RC_OK;
            }
        }

        /* item has not been previously registered: parse it using the communal memrefs pool */
        var parse = new rc_parse_state_t(self.memrefs);
        var lboard = new rc_lboard_t();
        rc_parse_lboard_internal(lboard, memaddr, 0, parse);
        if (parse.offset < 0)
            return parse.offset;

        self.lboards.Add(new rc_runtime_lboard_t
        {
            id = id,
            value = 0,
            lboard = lboard,
            buffer = lboard,
            invalid_memref = null,
            md5 = md5,
        });

        rc_reset_lboard(lboard);
        return RC_OK;
    }

    public static rc_lboard_t rc_runtime_get_lboard(rc_runtime_t self, uint id)
    {
        foreach (var l in self.lboards)
        {
            if (l.id == id && l.lboard != null)
                return l.lboard;
        }

        return null;
    }

    public static string rc_runtime_format_lboard_value(int value, int format) => rc_format_value(value, format);

    public static int rc_runtime_activate_richpresence(rc_runtime_t self, string script)
    {
        if (script == null)
            return RC_MISSING_DISPLAY_STRING;

        byte[] md5 = rc_runtime_checksum(script);

        if (self.richpresence != null && self.richpresence.richpresence != null && self.richpresence.md5.AsSpan().SequenceEqual(md5))
        {
            rc_reset_richpresence(self.richpresence.richpresence);
            return RC_OK;
        }

        var parse = new rc_parse_state_t(self.memrefs);
        var richpresence = new rc_richpresence_t();
        parse.variables = richpresence;
        rc_parse_richpresence_internal(richpresence, script, parse);
        if (parse.offset < 0)
        {
            self.richpresence = null;
            return parse.offset;
        }

        self.richpresence = new rc_runtime_richpresence_t { md5 = md5 };

        if (richpresence.first_display == null || richpresence.first_display.display == null)
        {
            self.richpresence.richpresence = null;
        }
        else
        {
            rc_reset_richpresence(richpresence);
            self.richpresence.richpresence = richpresence;
        }

        return RC_OK;
    }

    public static string rc_runtime_get_richpresence(rc_runtime_t self, rc_read_memory_func_t read_memory, object read_memory_ud)
    {
        if (self.richpresence != null && self.richpresence.richpresence != null)
        {
            var eval_state = rc_init_eval_state(read_memory, read_memory_ud);
            return rc_get_richpresence_display_string(self.richpresence.richpresence, eval_state);
        }

        return "";
    }

    public static void rc_runtime_do_frame(rc_runtime_t self, rc_runtime_event_handler_t event_handler, rc_read_memory_func_t read_memory, object ud)
    {
        rc_runtime_event_t runtime_event = default;

        runtime_event.value = 0;

        var eval_state = rc_init_eval_state(read_memory, ud);

        rc_update_memref_values(self.memrefs, eval_state);

        for (int i = self.triggers.Count - 1; i >= 0; --i)
        {
            var trigger = self.triggers[i].trigger;
            int old_state, new_state;
            uint old_measured_value;

            if (trigger == null)
                continue;

            if (self.triggers[i].invalid_memref != null)
            {
                runtime_event.type = RC_RUNTIME_EVENT_ACHIEVEMENT_DISABLED;
                runtime_event.id = self.triggers[i].id;
                runtime_event.value = (int)self.triggers[i].invalid_memref.address;

                trigger.state = RC_TRIGGER_STATE_DISABLED;
                self.triggers[i].invalid_memref = null;

                event_handler(runtime_event);

                runtime_event.value = 0; /* achievement loop expects this to stay at 0 */
                continue;
            }

            old_measured_value = trigger.measured_value;
            old_state = trigger.state;
            new_state = rc_test_trigger(trigger, eval_state);

            /* trigger->state doesn't actually change to RESET, RESET just serves as a notification.
             * handle the notification, then look at the actual state */
            if (new_state == RC_TRIGGER_STATE_RESET)
            {
                runtime_event.type = RC_RUNTIME_EVENT_ACHIEVEMENT_RESET;
                runtime_event.id = self.triggers[i].id;
                event_handler(runtime_event);

                new_state = trigger.state;
            }

            /* if the measured value changed and the achievement hasn't triggered, send a notification */
            if (trigger.measured_value != old_measured_value && old_measured_value != RC_MEASURED_UNKNOWN &&
                trigger.measured_target != 0 && trigger.measured_value <= trigger.measured_target &&
                new_state != RC_TRIGGER_STATE_TRIGGERED &&
                new_state != RC_TRIGGER_STATE_INACTIVE && new_state != RC_TRIGGER_STATE_WAITING)
            {
                runtime_event.type = RC_RUNTIME_EVENT_ACHIEVEMENT_PROGRESS_UPDATED;
                runtime_event.id = self.triggers[i].id;

                if (trigger.measured_as_percent != 0)
                {
                    /* if reporting measured value as a percentage, only send the notification if the percentage changes */
                    int old_percent = (int)(((ulong)old_measured_value * 100) / trigger.measured_target);
                    int new_percent = (int)(((ulong)trigger.measured_value * 100) / trigger.measured_target);
                    if (old_percent != new_percent)
                    {
                        runtime_event.value = new_percent;
                        event_handler(runtime_event);
                    }
                }
                else
                {
                    runtime_event.value = (int)trigger.measured_value;
                    event_handler(runtime_event);
                }

                runtime_event.value = 0; /* achievement loop expects this to stay at 0 */
            }

            /* if the state hasn't changed, there won't be any events raised */
            if (new_state == old_state)
                continue;

            /* raise an UNPRIMED event when changing from PRIMED to anything else */
            if (old_state == RC_TRIGGER_STATE_PRIMED)
            {
                runtime_event.type = RC_RUNTIME_EVENT_ACHIEVEMENT_UNPRIMED;
                runtime_event.id = self.triggers[i].id;
                event_handler(runtime_event);
            }

            /* raise events for each of the possible new states */
            switch (new_state)
            {
                case RC_TRIGGER_STATE_TRIGGERED:
                    runtime_event.type = RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED;
                    runtime_event.id = self.triggers[i].id;
                    event_handler(runtime_event);
                    break;

                case RC_TRIGGER_STATE_PAUSED:
                    runtime_event.type = RC_RUNTIME_EVENT_ACHIEVEMENT_PAUSED;
                    runtime_event.id = self.triggers[i].id;
                    event_handler(runtime_event);
                    break;

                case RC_TRIGGER_STATE_PRIMED:
                    runtime_event.type = RC_RUNTIME_EVENT_ACHIEVEMENT_PRIMED;
                    runtime_event.id = self.triggers[i].id;
                    event_handler(runtime_event);
                    break;

                case RC_TRIGGER_STATE_ACTIVE:
                    /* only raise ACTIVATED event when transitioning from an inactive state.
                     * note that inactive in this case means active but cannot trigger. */
                    if (old_state == RC_TRIGGER_STATE_WAITING || old_state == RC_TRIGGER_STATE_PAUSED)
                    {
                        runtime_event.type = RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED;
                        runtime_event.id = self.triggers[i].id;
                        event_handler(runtime_event);
                    }
                    break;
            }
        }

        for (int i = self.lboards.Count - 1; i >= 0; --i)
        {
            var lboard = self.lboards[i].lboard;
            int lboard_state;

            if (lboard == null)
                continue;

            if (self.lboards[i].invalid_memref != null)
            {
                runtime_event.type = RC_RUNTIME_EVENT_LBOARD_DISABLED;
                runtime_event.id = self.lboards[i].id;
                runtime_event.value = (int)self.lboards[i].invalid_memref.address;

                lboard.state = RC_LBOARD_STATE_DISABLED;
                self.lboards[i].invalid_memref = null;

                event_handler(runtime_event);
                continue;
            }

            lboard_state = lboard.state;
            switch (rc_evaluate_lboard(lboard, ref runtime_event.value, eval_state))
            {
                case RC_LBOARD_STATE_STARTED: /* leaderboard is running */
                    if (lboard_state != RC_LBOARD_STATE_STARTED)
                    {
                        self.lboards[i].value = runtime_event.value;

                        runtime_event.type = RC_RUNTIME_EVENT_LBOARD_STARTED;
                        runtime_event.id = self.lboards[i].id;
                        event_handler(runtime_event);
                    }
                    else if (runtime_event.value != self.lboards[i].value)
                    {
                        self.lboards[i].value = runtime_event.value;

                        runtime_event.type = RC_RUNTIME_EVENT_LBOARD_UPDATED;
                        runtime_event.id = self.lboards[i].id;
                        event_handler(runtime_event);
                    }
                    break;

                case RC_LBOARD_STATE_CANCELED:
                    if (lboard_state != RC_LBOARD_STATE_CANCELED)
                    {
                        runtime_event.type = RC_RUNTIME_EVENT_LBOARD_CANCELED;
                        runtime_event.id = self.lboards[i].id;
                        event_handler(runtime_event);
                    }
                    break;

                case RC_LBOARD_STATE_TRIGGERED:
                    if (lboard_state != RC_LBOARD_STATE_TRIGGERED)
                    {
                        runtime_event.type = RC_RUNTIME_EVENT_LBOARD_TRIGGERED;
                        runtime_event.id = self.lboards[i].id;
                        event_handler(runtime_event);
                    }
                    break;
            }
        }

        if (self.richpresence != null && self.richpresence.richpresence != null)
            rc_update_richpresence(self.richpresence.richpresence, eval_state);
    }

    public static void rc_runtime_reset(rc_runtime_t self)
    {
        foreach (var t in self.triggers)
        {
            if (t.trigger != null)
                rc_reset_trigger(t.trigger);
        }

        foreach (var l in self.lboards)
        {
            if (l.lboard != null)
                rc_reset_lboard(l.lboard);
        }

        if (self.richpresence != null && self.richpresence.richpresence != null)
            rc_reset_richpresence(self.richpresence.richpresence);
    }

    static bool rc_condset_contains_memref(rc_condset_t condset, rc_memref_t memref)
    {
        if (condset == null)
            return false;

        for (var cond = condset.conditions; cond != null; cond = cond.next)
        {
            if (rc_operand_is_memref(cond.operand1) && cond.operand1.value.memref == memref)
                return true;
            if (rc_operand_is_memref(cond.operand2) && cond.operand2.value.memref == memref)
                return true;
        }

        return false;
    }

    public static bool rc_value_contains_memref(rc_value_t value, rc_memref_t memref)
    {
        if (value == null)
            return false;

        for (var condset = value.conditions; condset != null; condset = condset.next)
        {
            if (rc_condset_contains_memref(condset, memref))
                return true;
        }

        return false;
    }

    public static bool rc_trigger_contains_memref(rc_trigger_t trigger, rc_memref_t memref)
    {
        if (trigger == null)
            return false;

        if (rc_condset_contains_memref(trigger.requirement, memref))
            return true;

        for (var condset = trigger.alternative; condset != null; condset = condset.next)
        {
            if (rc_condset_contains_memref(condset, memref))
                return true;
        }

        return false;
    }

    static void rc_runtime_invalidate_memref(rc_runtime_t self, rc_memref_t memref)
    {
        foreach (var t in self.triggers)
        {
            if (t.invalid_memref == null && rc_trigger_contains_memref(t.trigger, memref))
                t.invalid_memref = memref;
        }

        foreach (var l in self.lboards)
        {
            if (l.invalid_memref == null)
            {
                var lboard = l.lboard;
                if (lboard != null)
                {
                    if (rc_trigger_contains_memref(lboard.start, memref))
                    {
                        lboard.start.state = RC_TRIGGER_STATE_DISABLED;
                        l.invalid_memref = memref;
                    }

                    if (rc_trigger_contains_memref(lboard.cancel, memref))
                    {
                        lboard.cancel.state = RC_TRIGGER_STATE_DISABLED;
                        l.invalid_memref = memref;
                    }

                    if (rc_trigger_contains_memref(lboard.submit, memref))
                    {
                        lboard.submit.state = RC_TRIGGER_STATE_DISABLED;
                        l.invalid_memref = memref;
                    }

                    if (rc_value_contains_memref(lboard.value, memref))
                        l.invalid_memref = memref;
                }
            }
        }
    }

    public static void rc_runtime_invalidate_address(rc_runtime_t self, uint address)
    {
        foreach (var memref in self.memrefs.memrefs)
        {
            if (memref.address == address)
            {
                memref.value.type = RC_VALUE_TYPE_NONE;
                rc_runtime_invalidate_memref(self, memref);
            }
        }
    }

    public static void rc_runtime_validate_addresses(rc_runtime_t self, rc_runtime_event_handler_t event_handler, Func<uint, bool> validate_handler)
    {
        int num_invalid = 0;

        foreach (var memref in self.memrefs.memrefs)
        {
            if (!validate_handler(memref.address))
            {
                memref.value.type = RC_VALUE_TYPE_NONE;
                rc_runtime_invalidate_memref(self, memref);

                ++num_invalid;
            }
        }

        if (num_invalid != 0)
        {
            rc_runtime_event_t runtime_event = default;

            for (int i = self.triggers.Count - 1; i >= 0; --i)
            {
                var trigger = self.triggers[i].trigger;
                if (trigger != null && self.triggers[i].invalid_memref != null)
                {
                    runtime_event.type = RC_RUNTIME_EVENT_ACHIEVEMENT_DISABLED;
                    runtime_event.id = self.triggers[i].id;
                    runtime_event.value = (int)self.triggers[i].invalid_memref.address;

                    trigger.state = RC_TRIGGER_STATE_DISABLED;
                    self.triggers[i].invalid_memref = null;

                    event_handler(runtime_event);
                }
            }

            for (int i = self.lboards.Count - 1; i >= 0; --i)
            {
                var lboard = self.lboards[i].lboard;
                if (lboard != null && self.lboards[i].invalid_memref != null)
                {
                    runtime_event.type = RC_RUNTIME_EVENT_LBOARD_DISABLED;
                    runtime_event.id = self.lboards[i].id;
                    runtime_event.value = (int)self.lboards[i].invalid_memref.address;

                    lboard.state = RC_LBOARD_STATE_DISABLED;
                    self.lboards[i].invalid_memref = null;

                    event_handler(runtime_event);
                }
            }
        }
    }
}
