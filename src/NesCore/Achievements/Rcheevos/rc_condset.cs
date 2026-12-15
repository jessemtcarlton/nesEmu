// C# port of rcheevos src/runtime/rc_condset.c (MIT licence - see LICENSE-rcheevos.txt).
#nullable disable
#pragma warning disable CS8981 // lower-case type names mirror rcheevos
namespace NesCore.Achievements.Rcheevos;

public static partial class rc
{
    const int RC_CONDITION_CLASSIFICATION_COMBINING = 0;
    const int RC_CONDITION_CLASSIFICATION_PAUSE = 1;
    const int RC_CONDITION_CLASSIFICATION_RESET = 2;
    const int RC_CONDITION_CLASSIFICATION_HITTARGET = 3;
    const int RC_CONDITION_CLASSIFICATION_MEASURED = 4;
    const int RC_CONDITION_CLASSIFICATION_OTHER = 5;
    const int RC_CONDITION_CLASSIFICATION_INDIRECT = 6;

    static int rc_classify_condition(rc_condition_t cond)
    {
        switch (cond.type)
        {
            case RC_CONDITION_PAUSE_IF:
                return RC_CONDITION_CLASSIFICATION_PAUSE;

            case RC_CONDITION_RESET_IF:
                return RC_CONDITION_CLASSIFICATION_RESET;

            case RC_CONDITION_ADD_ADDRESS:
            case RC_CONDITION_ADD_SOURCE:
            case RC_CONDITION_SUB_SOURCE:
                /* these are handled by rc_modified_memref_t */
                return RC_CONDITION_CLASSIFICATION_INDIRECT;

            case RC_CONDITION_ADD_HITS:
            case RC_CONDITION_AND_NEXT:
            case RC_CONDITION_OR_NEXT:
            case RC_CONDITION_REMEMBER:
            case RC_CONDITION_RESET_NEXT_IF:
            case RC_CONDITION_SUB_HITS:
                return RC_CONDITION_CLASSIFICATION_COMBINING;

            case RC_CONDITION_MEASURED:
            case RC_CONDITION_MEASURED_IF:
                /* even if not measuring a hit target, we still want to evaluate it every frame */
                return RC_CONDITION_CLASSIFICATION_MEASURED;

            default:
                if (cond.required_hits != 0)
                    return RC_CONDITION_CLASSIFICATION_HITTARGET;

                return RC_CONDITION_CLASSIFICATION_OTHER;
        }
    }

    /// <summary>Counts the conditions by class with a throwaway parse state (its memrefs are discarded). Returns the
    /// number of conditions or an error code.</summary>
    static int rc_classify_conditions(rc_condset_t self, string s, int memaddr, rc_parse_state_t parent_parse)
    {
        var parse = new rc_parse_state_t(new rc_memrefs_t());
        var condition = new rc_condition_t();
        int classification;
        int index = 0;
        int chain_length = 1;

        parse.ignore_non_parse_errors = parent_parse.ignore_non_parse_errors;

        do
        {
            rc_parse_condition_internal(condition, s, ref memaddr, parse);

            if (parse.offset < 0)
                return parse.offset;

            ++index;

            classification = rc_classify_condition(condition);
            switch (classification)
            {
                case RC_CONDITION_CLASSIFICATION_COMBINING:
                    ++chain_length;
                    continue;

                case RC_CONDITION_CLASSIFICATION_INDIRECT:
                    ++self.num_indirect_conditions;
                    continue;

                case RC_CONDITION_CLASSIFICATION_PAUSE:
                    self.num_pause_conditions += (ushort)chain_length;
                    break;

                case RC_CONDITION_CLASSIFICATION_RESET:
                    self.num_reset_conditions += (ushort)chain_length;
                    break;

                case RC_CONDITION_CLASSIFICATION_HITTARGET:
                    self.num_hittarget_conditions += (ushort)chain_length;
                    break;

                case RC_CONDITION_CLASSIFICATION_MEASURED:
                    self.num_measured_conditions += (ushort)chain_length;
                    break;

                default:
                    self.num_other_conditions += (ushort)chain_length;
                    break;
            }

            chain_length = 1;
        } while (ch(s, memaddr++) == '_');

        /* any combining conditions that don't actually feed into a non-combining condition
         * need to still have space allocated for them. put them in "other" to match the
         * logic in rc_find_next_classification */
        self.num_other_conditions += (ushort)(chain_length - 1);

        return index;
    }

    static int rc_find_next_classification(string s, int memaddr)
    {
        var parse = new rc_parse_state_t(new rc_memrefs_t());
        var condition = new rc_condition_t();
        int classification;

        do
        {
            rc_parse_condition_internal(condition, s, ref memaddr, parse);
            if (parse.offset < 0)
                break;

            classification = rc_classify_condition(condition);
            switch (classification)
            {
                case RC_CONDITION_CLASSIFICATION_COMBINING:
                case RC_CONDITION_CLASSIFICATION_INDIRECT:
                    break;

                default:
                    return classification;
            }
        } while (ch(s, memaddr++) == '_');

        return RC_CONDITION_CLASSIFICATION_OTHER;
    }

    static void rc_condition_update_recall_operand(ref rc_operand_t operand, in rc_operand_t remember)
    {
        if (operand.type == RC_OPERAND_RECALL)
        {
            if (rc_operand_type_is_memref(operand.memref_access_type) && operand.value.memref == null)
            {
                operand = remember;
                operand.memref_access_type = operand.type;
                operand.type = RC_OPERAND_RECALL;
            }
        }
        else if (rc_operand_is_memref(operand) && operand.value.memref != null && operand.value.memref.value.memref_type == RC_MEMREF_TYPE_MODIFIED_MEMREF)
        {
            var modified_memref = (rc_modified_memref_t)operand.value.memref;
            rc_condition_update_recall_operand(ref modified_memref.parent, remember);
            rc_condition_update_recall_operand(ref modified_memref.modifier, remember);
        }
    }

    static void rc_update_condition_pause_remember(rc_condset_t self)
    {
        rc_condition_t pause_remember_condition = null;
        var block = self.condition_block;
        int end_pause_condition = self.num_pause_conditions;

        /* ASSERT: pause conditions are first conditions */
        for (int i = 0; i < end_pause_condition; ++i)
        {
            var condition = block[i];
            if (condition.type == RC_CONDITION_REMEMBER)
            {
                pause_remember_condition = condition;
            }
            else if (pause_remember_condition == null)
            {
                /* if we picked up a non-pause remember, discard it */
                if (condition.operand1.type == RC_OPERAND_RECALL &&
                    rc_operand_type_is_memref(condition.operand1.memref_access_type))
                {
                    condition.operand1.value.memref = null;
                }

                if (condition.operand2.type == RC_OPERAND_RECALL &&
                    rc_operand_type_is_memref(condition.operand2.memref_access_type))
                {
                    condition.operand2.value.memref = null;
                }
            }
        }

        if (pause_remember_condition != null)
        {
            var pause_remember = pause_remember_condition.operand1;
            var pause_set = new HashSet<rc_condition_t>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < end_pause_condition; ++i) pause_set.Add(block[i]);

            for (var condition = self.conditions; condition != null; condition = condition.next)
            {
                if (!pause_set.Contains(condition))
                {
                    /* if we didn't find a remember for a non-pause condition, use the last pause remember */
                    rc_condition_update_recall_operand(ref condition.operand1, pause_remember);
                    rc_condition_update_recall_operand(ref condition.operand2, pause_remember);
                }

                /* Anything after this point will have already been handled */
                if (condition.type == RC_CONDITION_REMEMBER)
                    break;
            }
        }
    }

    public static rc_condset_t rc_parse_condset(string s, ref int memaddr, rc_parse_state_t parse)
    {
        rc_condset_t self;
        rc_condition_t condition;
        int classification, combining_classification = RC_CONDITION_CLASSIFICATION_COMBINING;
        uint measured_target = 0;
        int result;

        char c0 = ch(s, memaddr);
        if (c0 == 'S' || c0 == 's' || c0 == '\0')
        {
            /* empty group - editor allows it, so we have to support it */
            return new rc_condset_t();
        }

        self = new rc_condset_t();
        result = rc_classify_conditions(self, s, memaddr, parse);
        if (result < 0)
        {
            parse.offset = result;
            return null;
        }

        var block = new rc_condition_t[result];
        self.condition_block = block;
        int pause_conditions = 0;
        int reset_conditions = pause_conditions + self.num_pause_conditions;
        int hittarget_conditions = reset_conditions + self.num_reset_conditions;
        int measured_conditions = hittarget_conditions + self.num_hittarget_conditions;
        int other_conditions = measured_conditions + self.num_measured_conditions;
        int indirect_conditions = other_conditions + self.num_other_conditions;

        rc_condition_t last = null;

        /* prevent bleedthrough of incomplete conditions from other groups */
        parse.addsource_oper = RC_OPERATOR_NONE;
        parse.addsource_parent.type = RC_OPERAND_NONE;
        parse.indirect_parent.type = RC_OPERAND_NONE;

        /* each condition set has a functionally new recall accumulator */
        parse.remember.type = RC_OPERAND_NONE;

        for (; ; )
        {
            condition = new rc_condition_t();
            rc_parse_condition_internal(condition, s, ref memaddr, parse);

            if (parse.offset < 0)
                return null;

            if (condition.oper == RC_OPERATOR_NONE && parse.ignore_non_parse_errors == 0)
            {
                switch (condition.type)
                {
                    case RC_CONDITION_ADD_ADDRESS:
                    case RC_CONDITION_ADD_SOURCE:
                    case RC_CONDITION_SUB_SOURCE:
                    case RC_CONDITION_REMEMBER:
                        /* these conditions don't require a right hand side (implied *1) */
                        break;

                    case RC_CONDITION_MEASURED:
                        /* right hand side is not required when Measured is used in a value */
                        if (parse.is_value != 0)
                            break;
                        parse.offset = RC_INVALID_OPERATOR;
                        return null;

                    default:
                        parse.offset = RC_INVALID_OPERATOR;
                        return null;
                }
            }

            switch (condition.type)
            {
                case RC_CONDITION_MEASURED:
                    if (measured_target != 0)
                    {
                        /* multiple Measured flags cannot exist in the same group */
                        if (parse.ignore_non_parse_errors == 0)
                        {
                            parse.offset = RC_MULTIPLE_MEASURED;
                            return null;
                        }
                    }
                    else if (parse.is_value != 0)
                    {
                        measured_target = unchecked((uint)-1);
                        if (!rc_operator_is_modifying(condition.oper))
                        {
                            /* measuring comparison in a value results in a tally (hit count). set target to MAX_INT */
                            condition.required_hits = measured_target;
                        }
                    }
                    else if (condition.required_hits != 0)
                    {
                        measured_target = condition.required_hits;
                    }
                    else if (condition.operand2.type == RC_OPERAND_CONST)
                    {
                        measured_target = condition.operand2.value.num;
                    }
                    else if (condition.operand2.type == RC_OPERAND_FP)
                    {
                        measured_target = unchecked((uint)(long)condition.operand2.value.dbl);
                    }
                    else if (parse.ignore_non_parse_errors == 0)
                    {
                        parse.offset = RC_INVALID_MEASURED_TARGET;
                        return null;
                    }

                    if (parse.measured_target != 0 && measured_target != parse.measured_target)
                    {
                        /* multiple Measured flags in separate groups must have the same target */
                        if (parse.ignore_non_parse_errors == 0)
                        {
                            parse.offset = RC_MULTIPLE_MEASURED;
                            return null;
                        }
                    }

                    parse.measured_target = measured_target;
                    break;

                case RC_CONDITION_STANDARD:
                case RC_CONDITION_TRIGGER:
                    /* these flags are not allowed in value expressions */
                    if (parse.is_value != 0 && parse.ignore_non_parse_errors == 0)
                    {
                        parse.offset = RC_INVALID_VALUE_FLAG;
                        return null;
                    }
                    break;
            }

            rc_condition_update_parse_state(condition, parse);

            classification = rc_classify_condition(condition);
            if (classification == RC_CONDITION_CLASSIFICATION_COMBINING)
            {
                if (combining_classification == RC_CONDITION_CLASSIFICATION_COMBINING)
                {
                    if (ch(s, memaddr) == '_')
                        combining_classification = rc_find_next_classification(s, memaddr + 1); /* skip over '_' */
                    else
                        combining_classification = RC_CONDITION_CLASSIFICATION_OTHER;
                }

                classification = combining_classification;
            }
            else if (classification != RC_CONDITION_CLASSIFICATION_INDIRECT)
            {
                /* if it's not COMBINING or INDIRECT, reset so it will get recalculated for the next clause */
                combining_classification = RC_CONDITION_CLASSIFICATION_COMBINING;
            }

            switch (classification)
            {
                case RC_CONDITION_CLASSIFICATION_PAUSE: block[pause_conditions++] = condition; break;
                case RC_CONDITION_CLASSIFICATION_RESET: block[reset_conditions++] = condition; break;
                case RC_CONDITION_CLASSIFICATION_HITTARGET: block[hittarget_conditions++] = condition; break;
                case RC_CONDITION_CLASSIFICATION_MEASURED: block[measured_conditions++] = condition; break;
                case RC_CONDITION_CLASSIFICATION_INDIRECT: block[indirect_conditions++] = condition; break;
                default: block[other_conditions++] = condition; break;
            }

            if (last == null) self.conditions = condition; else last.next = condition;
            last = condition;

            if (ch(s, memaddr) != '_')
                break;

            memaddr++;
        }

        if (last != null) last.next = null;

        self.has_pause = (byte)(self.num_pause_conditions > 0 ? 1 : 0);
        if (self.has_pause != 0 && parse.remember.type != RC_OPERAND_NONE)
            rc_update_condition_pause_remember(self);

        return self;
    }

    static byte rc_condset_evaluate_condition_no_add_hits(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        /* evaluate the current condition */
        byte cond_valid = (byte)rc_test_condition(condition, eval_state);
        condition.is_true = cond_valid;

        if (eval_state.reset_next != 0)
        {
            /* previous ResetNextIf resets the hit count on this condition and prevents it from being true */
            eval_state.was_cond_reset |= (byte)(condition.current_hits != 0 ? 1 : 0);

            condition.current_hits = 0;
            cond_valid = 0;
        }
        else
        {
            /* apply chained logic flags */
            cond_valid &= eval_state.and_next;
            cond_valid |= eval_state.or_next;

            if (cond_valid != 0)
            {
                /* true conditions should update their hit count */
                eval_state.has_hits = 1;

                if (condition.required_hits == 0)
                {
                    /* no target hit count, just keep tallying */
                    ++condition.current_hits;
                }
                else if (condition.current_hits < condition.required_hits)
                {
                    /* target hit count hasn't been met, tally and revalidate - only true if hit count becomes met */
                    ++condition.current_hits;
                    cond_valid = (byte)(condition.current_hits == condition.required_hits ? 1 : 0);
                }
                else
                {
                    /* target hit count has been met, do nothing */
                }
            }
            else if (condition.current_hits > 0)
            {
                /* target has been true in the past, if the hit target is met, consider it true now */
                eval_state.has_hits = 1;
                cond_valid = (byte)(condition.current_hits == condition.required_hits ? 1 : 0);
            }
        }

        /* reset chained logic flags for the next condition */
        eval_state.and_next = 1;
        eval_state.or_next = 0;

        return cond_valid;
    }

    static uint rc_condset_evaluate_total_hits(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        uint total_hits = condition.current_hits;

        if (condition.required_hits != 0)
        {
            /* if the condition has a target hit count, we have to recalculate cond_valid including the AddHits counter */
            int signed_hits = unchecked((int)condition.current_hits + eval_state.add_hits);
            total_hits = (signed_hits >= 0) ? (uint)signed_hits : 0;
        }
        else
        {
            /* no target hit count. we can't tell if the add_hits value is from this frame or not, so ignore it.
               complex condition will only be true if the current condition is true */
        }

        eval_state.add_hits = 0;

        return total_hits;
    }

    static byte rc_condset_evaluate_condition(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        byte cond_valid = rc_condset_evaluate_condition_no_add_hits(condition, eval_state);

        if (eval_state.add_hits != 0 && condition.required_hits != 0)
        {
            uint total_hits = rc_condset_evaluate_total_hits(condition, eval_state);
            cond_valid = (byte)(total_hits >= condition.required_hits ? 1 : 0);
        }

        /* reset logic flags for the next condition */
        eval_state.reset_next = 0;

        return cond_valid;
    }

    static void rc_condset_evaluate_standard(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        byte cond_valid = rc_condset_evaluate_condition(condition, eval_state);

        eval_state.is_true &= cond_valid;
        eval_state.is_primed &= cond_valid;

        if (cond_valid == 0 && eval_state.can_short_curcuit != 0)
            eval_state.stop_processing = 1;
    }

    static void rc_condset_evaluate_pause_if(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        byte cond_valid = rc_condset_evaluate_condition(condition, eval_state);

        if (cond_valid != 0)
        {
            eval_state.is_paused = 1;

            /* set cannot be valid if it's paused */
            eval_state.is_true = eval_state.is_primed = 0;

            /* as soon as we find a PauseIf that evaluates to true, stop processing the rest of the group */
            eval_state.stop_processing = 1;
        }
        else if (condition.required_hits == 0)
        {
            /* PauseIf didn't evaluate true, and doesn't have a HitCount, reset the HitCount to indicate the condition didn't match */
            condition.current_hits = 0;
        }
        else
        {
            /* PauseIf has a HitCount that hasn't been met, ignore it for now. */
        }
    }

    static void rc_condset_evaluate_reset_if(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        byte cond_valid = rc_condset_evaluate_condition(condition, eval_state);

        if (cond_valid != 0)
        {
            /* flag the condition as being responsible for the reset */
            /* make sure not to modify bit0, as we use bitwise-and operators to combine truthiness */
            condition.is_true |= 0x02;

            /* set cannot be valid if we've hit a reset condition */
            eval_state.is_true = eval_state.is_primed = 0;

            /* let caller know to reset all hit counts */
            eval_state.was_reset = 1;

            /* can stop processing once an active ResetIf is encountered */
            eval_state.stop_processing = 1;
        }
    }

    static void rc_condset_evaluate_trigger(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        byte cond_valid = rc_condset_evaluate_condition(condition, eval_state);

        eval_state.is_true &= cond_valid;
    }

    static void rc_condset_evaluate_measured(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        if (condition.required_hits == 0)
        {
            rc_condset_evaluate_standard(condition, eval_state);

            /* Measured condition without a hit target measures the value of the left operand */
            rc_evaluate_operand(ref eval_state.measured_value, condition.operand1, eval_state);
            eval_state.measured_from_hits = 0;
        }
        else
        {
            /* this largely mimicks rc_condset_evaluate_condition, but captures the total_hits */
            byte cond_valid = rc_condset_evaluate_condition_no_add_hits(condition, eval_state);
            uint total_hits = rc_condset_evaluate_total_hits(condition, eval_state);

            cond_valid = (byte)(total_hits >= condition.required_hits ? 1 : 0);
            eval_state.is_true &= cond_valid;
            eval_state.is_primed &= cond_valid;

            /* if there is a hit target, capture the current hits */
            eval_state.measured_value.value.u32 = total_hits;
            eval_state.measured_value.type = RC_VALUE_TYPE_UNSIGNED;
            eval_state.measured_from_hits = 1;

            /* reset logic flags for the next condition */
            eval_state.reset_next = 0;
        }
    }

    static void rc_condset_evaluate_measured_if(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        byte cond_valid = rc_condset_evaluate_condition(condition, eval_state);

        eval_state.is_true &= cond_valid;
        eval_state.is_primed &= cond_valid;
        eval_state.can_measure &= cond_valid;
    }

    static void rc_condset_evaluate_add_hits(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        rc_condset_evaluate_condition_no_add_hits(condition, eval_state);

        eval_state.add_hits = unchecked(eval_state.add_hits + (int)condition.current_hits);

        /* ResetNextIf was applied to this AddHits condition; don't apply it to future conditions */
        eval_state.reset_next = 0;
    }

    static void rc_condset_evaluate_sub_hits(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        rc_condset_evaluate_condition_no_add_hits(condition, eval_state);

        eval_state.add_hits = unchecked(eval_state.add_hits - (int)condition.current_hits);

        /* ResetNextIf was applied to this AddHits condition; don't apply it to future conditions */
        eval_state.reset_next = 0;
    }

    static void rc_condset_evaluate_reset_next_if(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        eval_state.reset_next = rc_condset_evaluate_condition_no_add_hits(condition, eval_state);
    }

    static void rc_condset_evaluate_and_next(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        eval_state.and_next = rc_condset_evaluate_condition_no_add_hits(condition, eval_state);
    }

    static void rc_condset_evaluate_or_next(rc_condition_t condition, rc_eval_state_t eval_state)
    {
        eval_state.or_next = rc_condset_evaluate_condition_no_add_hits(condition, eval_state);
    }

    public static void rc_test_condset_internal(rc_condition_t[] block, int first, int num_conditions,
                                                rc_eval_state_t eval_state, bool can_short_circuit)
    {
        int condition_end = first + num_conditions;
        for (int i = first; i < condition_end; ++i)
        {
            var condition = block[i];
            switch (condition.type)
            {
                case RC_CONDITION_STANDARD:
                    rc_condset_evaluate_standard(condition, eval_state);
                    break;
                case RC_CONDITION_PAUSE_IF:
                    rc_condset_evaluate_pause_if(condition, eval_state);
                    break;
                case RC_CONDITION_RESET_IF:
                    rc_condset_evaluate_reset_if(condition, eval_state);
                    break;
                case RC_CONDITION_TRIGGER:
                    rc_condset_evaluate_trigger(condition, eval_state);
                    break;
                case RC_CONDITION_MEASURED:
                    rc_condset_evaluate_measured(condition, eval_state);
                    break;
                case RC_CONDITION_MEASURED_IF:
                    rc_condset_evaluate_measured_if(condition, eval_state);
                    break;

                case RC_CONDITION_ADD_SOURCE:
                case RC_CONDITION_SUB_SOURCE:
                case RC_CONDITION_ADD_ADDRESS:
                case RC_CONDITION_REMEMBER:
                    /* these are handled by rc_modified_memref_t */
                    break;

                case RC_CONDITION_ADD_HITS:
                    rc_condset_evaluate_add_hits(condition, eval_state);
                    break;
                case RC_CONDITION_SUB_HITS:
                    rc_condset_evaluate_sub_hits(condition, eval_state);
                    break;
                case RC_CONDITION_RESET_NEXT_IF:
                    rc_condset_evaluate_reset_next_if(condition, eval_state);
                    break;
                case RC_CONDITION_AND_NEXT:
                    rc_condset_evaluate_and_next(condition, eval_state);
                    break;
                case RC_CONDITION_OR_NEXT:
                    rc_condset_evaluate_or_next(condition, eval_state);
                    break;

                default:
                    eval_state.stop_processing = 1;
                    eval_state.is_true = eval_state.is_primed = 0;
                    break;
            }

            if (eval_state.stop_processing != 0 && can_short_circuit)
                break;
        }
    }

    public static int rc_test_condset(rc_condset_t self, rc_eval_state_t eval_state)
    {
        /* reset the condition processing state before processing each condset. do not reset the trigger processing state. */
        eval_state.measured_value.type = RC_VALUE_TYPE_NONE;
        eval_state.add_hits = 0;
        eval_state.is_true = 1;
        eval_state.is_primed = 1;
        eval_state.is_paused = 0;
        eval_state.can_measure = 1;
        eval_state.measured_from_hits = 0;
        eval_state.and_next = 1;
        eval_state.or_next = 0;
        eval_state.reset_next = 0;
        eval_state.stop_processing = 0;

        /* the conditions array is allocated immediately after the rc_condset_t, without a separate pointer */
        var conditions = self.condition_block;
        int pos = 0;

        if (self.num_pause_conditions != 0)
        {
            /* one or more Pause conditions exist. if any of them are true (eval_state->is_paused),
             * stop processing this group */
            rc_test_condset_internal(conditions, pos, self.num_pause_conditions, eval_state, true);

            self.is_paused = eval_state.is_paused;
            if (self.is_paused != 0)
            {
                /* condset is paused. stop processing immediately. */
                return 0;
            }

            pos += self.num_pause_conditions;
        }

        if (self.num_reset_conditions != 0)
        {
            /* one or more Reset conditions exists. if any of them are true (eval_state->was_reset),
             * we'll skip some of the later steps */
            rc_test_condset_internal(conditions, pos, self.num_reset_conditions, eval_state, eval_state.can_short_curcuit != 0);
            pos += self.num_reset_conditions;
        }

        if (self.num_hittarget_conditions != 0)
        {
            /* one or more hit target conditions exists. these must be processed every frame,
             * unless their hit count is going to be reset */
            if (eval_state.was_reset == 0)
                rc_test_condset_internal(conditions, pos, self.num_hittarget_conditions, eval_state, false);

            pos += self.num_hittarget_conditions;
        }

        if (self.num_measured_conditions != 0)
        {
            /* IMPORTANT: reset hit counts on these conditions before processing them so
             *            the MeasuredIf logic and Measured value are correct.
             *      NOTE: a ResetIf in a later alt group may not have been processed yet.
             *            Accept that as a weird edge case, and just recommend the user
             *            move the ResetIf if it becomes a problem. */
            if (eval_state.was_reset != 0)
            {
                for (int i = 0; i < self.num_measured_conditions; ++i)
                    conditions[pos + i].current_hits = 0;
            }

            /* the measured value must be calculated every frame, even if hit counts will be reset */
            rc_test_condset_internal(conditions, pos, self.num_measured_conditions, eval_state, false);
            pos += self.num_measured_conditions;

            if (eval_state.measured_value.type != RC_VALUE_TYPE_NONE)
            {
                /* if a MeasuredIf was false (!eval_state->can_measure), or the measured
                 * value is a hitcount and a ResetIf is true, zero out the measured value */
                if (eval_state.can_measure == 0 ||
                    (eval_state.measured_from_hits != 0 && eval_state.was_reset != 0))
                {
                    eval_state.measured_value.type = RC_VALUE_TYPE_UNSIGNED;
                    eval_state.measured_value.value.u32 = 0;
                }
            }
        }

        if (self.num_other_conditions != 0)
        {
            /* the remaining conditions only need to be evaluated if the rest of the condset is true */
            if (eval_state.is_true != 0)
                rc_test_condset_internal(conditions, pos, self.num_other_conditions, eval_state, eval_state.can_short_curcuit != 0);
            /* something else is false. if we can't short circuit, and there wasn't a reset, we still need to evaluate these */
            else if (eval_state.can_short_curcuit == 0 && eval_state.was_reset == 0)
                rc_test_condset_internal(conditions, pos, self.num_other_conditions, eval_state, eval_state.can_short_curcuit != 0);
        }

        return eval_state.is_true;
    }

    public static void rc_reset_condset(rc_condset_t self)
    {
        for (var condition = self.conditions; condition != null; condition = condition.next)
            condition.current_hits = 0;
    }
}
