// C# port of rcheevos src/runtime/rc_lboard.c (MIT licence - see LICENSE-rcheevos.txt).
#nullable disable
#pragma warning disable CS8981 // lower-case type names mirror rcheevos
namespace NesCore.Achievements.Rcheevos;

public static partial class rc
{
    const int RC_LBOARD_START = 1 << 0;
    const int RC_LBOARD_CANCEL = 1 << 1;
    const int RC_LBOARD_SUBMIT = 1 << 2;
    const int RC_LBOARD_VALUE = 1 << 3;
    const int RC_LBOARD_PROGRESS = 1 << 4;
    const int RC_LBOARD_COMPLETE = RC_LBOARD_START | RC_LBOARD_CANCEL | RC_LBOARD_SUBMIT | RC_LBOARD_VALUE;

    static bool lboard_field(string s, int p, char a, char b, char c) =>
        char.ToLowerInvariant(ch(s, p)) == a && char.ToLowerInvariant(ch(s, p + 1)) == b &&
        char.ToLowerInvariant(ch(s, p + 2)) == c && ch(s, p + 3) == ':';

    public static void rc_parse_lboard_internal(rc_lboard_t self, string s, int memaddr, rc_parse_state_t parse)
    {
        int found = 0;
        self.progress = null;

        for (; ; )
        {
            if (lboard_field(s, memaddr, 's', 't', 'a'))
            {
                if ((found & RC_LBOARD_START) != 0)
                {
                    parse.offset = RC_DUPLICATED_START;
                    return;
                }

                memaddr += 4;
                if (ch(s, memaddr) != '\0' && ch(s, memaddr) != ':')
                {
                    found |= RC_LBOARD_START;
                    rc_parse_trigger_internal(self.start, s, ref memaddr, parse);
                }
            }
            else if (lboard_field(s, memaddr, 'c', 'a', 'n'))
            {
                if ((found & RC_LBOARD_CANCEL) != 0)
                {
                    parse.offset = RC_DUPLICATED_CANCEL;
                    return;
                }

                memaddr += 4;
                if (ch(s, memaddr) != '\0' && ch(s, memaddr) != ':')
                {
                    found |= RC_LBOARD_CANCEL;
                    rc_parse_trigger_internal(self.cancel, s, ref memaddr, parse);
                }
            }
            else if (lboard_field(s, memaddr, 's', 'u', 'b'))
            {
                if ((found & RC_LBOARD_SUBMIT) != 0)
                {
                    parse.offset = RC_DUPLICATED_SUBMIT;
                    return;
                }

                memaddr += 4;
                if (ch(s, memaddr) != '\0' && ch(s, memaddr) != ':')
                {
                    found |= RC_LBOARD_SUBMIT;
                    rc_parse_trigger_internal(self.submit, s, ref memaddr, parse);
                }
            }
            else if (lboard_field(s, memaddr, 'v', 'a', 'l'))
            {
                if ((found & RC_LBOARD_VALUE) != 0)
                {
                    parse.offset = RC_DUPLICATED_VALUE;
                    return;
                }

                memaddr += 4;
                if (ch(s, memaddr) != '\0' && ch(s, memaddr) != ':')
                {
                    found |= RC_LBOARD_VALUE;
                    rc_parse_value_internal(self.value, s, ref memaddr, parse);
                }
            }
            else if (lboard_field(s, memaddr, 'p', 'r', 'o'))
            {
                if ((found & RC_LBOARD_PROGRESS) != 0)
                {
                    parse.offset = RC_DUPLICATED_PROGRESS;
                    return;
                }

                memaddr += 4;
                if (ch(s, memaddr) != '\0' && ch(s, memaddr) != ':')
                {
                    found |= RC_LBOARD_PROGRESS;

                    self.progress = new rc_value_t();
                    rc_parse_value_internal(self.progress, s, ref memaddr, parse);
                }
            }

            /* encountered an error parsing one of the parts */
            if (parse.offset < 0)
                return;

            /* end of string, or end of quoted string - stop processing */
            if (ch(s, memaddr) == '\0' || ch(s, memaddr) == '\"')
                break;

            /* expect two colons between fields */
            if (ch(s, memaddr) != ':' || ch(s, memaddr + 1) != ':')
            {
                parse.offset = RC_INVALID_LBOARD_FIELD;
                return;
            }

            memaddr += 2;
        }

        if ((found & RC_LBOARD_COMPLETE) != RC_LBOARD_COMPLETE)
        {
            if ((found & RC_LBOARD_START) == 0)
                parse.offset = RC_MISSING_START;
            else if ((found & RC_LBOARD_CANCEL) == 0)
                parse.offset = RC_MISSING_CANCEL;
            else if ((found & RC_LBOARD_SUBMIT) == 0)
                parse.offset = RC_MISSING_SUBMIT;
            else if ((found & RC_LBOARD_VALUE) == 0)
                parse.offset = RC_MISSING_VALUE;

            return;
        }

        self.state = RC_LBOARD_STATE_WAITING;
        self.memrefs = null;
    }

    /// <summary>Parses a standalone leaderboard that owns its memrefs. Returns null on error.</summary>
    public static rc_lboard_t rc_parse_lboard(string memaddr) => rc_parse_lboard(memaddr, out _);

    public static rc_lboard_t rc_parse_lboard(string memaddr, out int error)
    {
        error = RC_INVALID_MEMORY_OPERAND;
        if (memaddr == null)
            return null;

        var memrefs = new rc_memrefs_t();
        var parse = new rc_parse_state_t(memrefs);
        var lboard = new rc_lboard_t();
        rc_parse_lboard_internal(lboard, memaddr, 0, parse);
        lboard.memrefs = memrefs;
        error = parse.offset;
        return (parse.offset >= 0) ? lboard : null;
    }

    public static int rc_lboard_size(string memaddr)
    {
        var l = rc_parse_lboard(memaddr, out int error);
        return l != null ? 1 : error;
    }

    static void rc_update_lboard_memrefs(rc_lboard_t self, rc_eval_state_t eval_state)
    {
        if (self.memrefs != null)
            rc_update_memref_values(self.memrefs, eval_state);
    }

    public static rc_memrefs_t rc_lboard_get_memrefs(rc_lboard_t self) => self.memrefs;

    public static int rc_evaluate_lboard(rc_lboard_t self, ref int value, rc_eval_state_t eval_state)
    {
        bool start_ok, cancel_ok, submit_ok;

        rc_update_lboard_memrefs(self, eval_state);

        if (self.state == RC_LBOARD_STATE_INACTIVE || self.state == RC_LBOARD_STATE_DISABLED)
            return RC_LBOARD_STATE_INACTIVE;

        /* these are always tested once every frame, to ensure hit counts work properly */
        self.start.state = RC_TRIGGER_STATE_ACTIVE;
        start_ok = rc_test_trigger(self.start, eval_state) == RC_TRIGGER_STATE_TRIGGERED;

        self.cancel.state = RC_TRIGGER_STATE_ACTIVE;
        cancel_ok = rc_test_trigger(self.cancel, eval_state) == RC_TRIGGER_STATE_TRIGGERED;

        self.submit.state = RC_TRIGGER_STATE_ACTIVE;
        submit_ok = rc_test_trigger(self.submit, eval_state) == RC_TRIGGER_STATE_TRIGGERED;

        switch (self.state)
        {
            case RC_LBOARD_STATE_WAITING:
            case RC_LBOARD_STATE_TRIGGERED:
            case RC_LBOARD_STATE_CANCELED:
                /* don't activate/reactivate until the start condition becomes false */
                if (start_ok)
                {
                    value = 0;
                    return RC_LBOARD_STATE_INACTIVE; /* just return inactive for all of these */
                }

                /* start condition is false, allow the leaderboard to start on future frames */
                self.state = RC_LBOARD_STATE_ACTIVE;
                break;

            case RC_LBOARD_STATE_ACTIVE:
                /* leaderboard attempt is not in progress. if the start condition is true and the cancel condition is not, start the attempt */
                if (start_ok && !cancel_ok)
                {
                    if (submit_ok)
                    {
                        /* start and submit are both true in the same frame, just submit without announcing the leaderboard is available */
                        self.state = RC_LBOARD_STATE_TRIGGERED;
                    }
                    else if (self.start.requirement == null && self.start.alternative == null)
                    {
                        /* start trigger is empty. assume the leaderboard is in development and ignore */
                    }
                    else
                    {
                        /* start the leaderboard attempt */
                        self.state = RC_LBOARD_STATE_STARTED;
                    }

                    /* reset any hit counts in the value */
                    if (self.progress != null)
                        rc_reset_value(self.progress);

                    rc_reset_value(self.value);
                }
                break;

            case RC_LBOARD_STATE_STARTED:
                /* leaderboard attempt in progress */
                if (cancel_ok)
                {
                    /* cancel condition is true, abort the attempt */
                    self.state = RC_LBOARD_STATE_CANCELED;
                }
                else if (submit_ok)
                {
                    /* submit condition is true, submit the current value */
                    self.state = RC_LBOARD_STATE_TRIGGERED;
                }
                break;
        }

        /* Calculate the value */
        switch (self.state)
        {
            case RC_LBOARD_STATE_STARTED:
                if (self.progress != null)
                {
                    value = rc_evaluate_value(self.progress, eval_state);
                    break;
                }
                value = rc_evaluate_value(self.value, eval_state);
                break;

            case RC_LBOARD_STATE_TRIGGERED:
                value = rc_evaluate_value(self.value, eval_state);
                break;

            default:
                value = 0;
                break;
        }

        return self.state;
    }

    public static bool rc_lboard_state_active(int state) => state != RC_LBOARD_STATE_DISABLED && state != RC_LBOARD_STATE_INACTIVE;

    public static void rc_reset_lboard(rc_lboard_t self)
    {
        if (self == null)
            return;

        self.state = RC_LBOARD_STATE_WAITING;

        rc_reset_trigger(self.start);
        rc_reset_trigger(self.submit);
        rc_reset_trigger(self.cancel);

        if (self.progress != null)
            rc_reset_value(self.progress);

        rc_reset_value(self.value);
    }
}
