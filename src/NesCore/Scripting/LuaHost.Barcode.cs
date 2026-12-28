using MoonSharp.Interpreter;

namespace NesCore.Scripting;

// barcode.*: the Datach Joint ROM System's barcode reader (DatachBarcode; NES only). A swipe changes the game, so it raises while
// netplay or hardcore mode runs, as joypad.set does.
//   barcode.swipe(number)  -> true, or false and the reason (no Datach game, a number the reader refuses)
//   barcode.busy()         -> true while a swipe is passing the reader
//   barcode.check(number)  -> the number made whole (spaces dropped, a 12- or 7-digit number given its check digit), or nil and the reason
public sealed partial class LuaHost
{
    void RegisterBarcode(Table g)
    {
        var t = NewTable();
        g["barcode"] = t;
        Fn(t, "swipe", a =>
        {
            RequireWritable("barcode.swipe");
            string code = Str(a, 0, "swipe");
            if (_nes.Barcode is not { } reader) return DynValue.NewTuple(B(false), DynValue.NewString("no barcode reader: the game is not a Datach game"));
            try { reader.Swipe(code); }
            catch (FormatException e) { return DynValue.NewTuple(B(false), DynValue.NewString(e.Message)); }
            return B(true);
        });
        Fn(t, "busy", _ => B(_nes.Barcode?.Busy == true));
        Fn(t, "check", a =>
        {
            try { return DynValue.NewString(DatachBarcode.Normalize(Str(a, 0, "check"))); }
            catch (FormatException e) { return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(e.Message)); }
        });
    }
}
