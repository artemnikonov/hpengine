// Log-only diagnostic for the HPAIController runaway (HP3): names the controller at the first "Accessed None" of each
// site inside an HPAIController (or subclass) and just before the 10M-jump guard fires. Reads only; writes no Core
// state; runs only on an Accessed None / the trip itself, so there is no per-tick cost. Rate-limited.
using System;
using System.Collections.Generic;
using System.Text;
using HP1.Core;

namespace HP1.UEScript
{
    public partial class UEInterpreter
    {
        const int AiDiagSiteLimit = 24, AiDiagRunawayLimit = 4;
        static readonly HashSet<string> _aiDiagSites = new();
        static int _aiDiagRunaways;

        static bool IsAiController(UEObject o) => o?.Class is { } c && ClassIsA(c, "HPAIController");

        internal void AiDiagAccessedNone(UEFrame frame, int pos)
        {
            UEObject o = frame.Object;
            if (!IsAiController(o) || _aiDiagSites.Count >= AiDiagSiteLimit) return;
            string site = $"{o.Class.Name}.{frame.Func?.Name} at pos {pos}";
            if (_aiDiagSites.Add(site))
                UETrace.Info(FormatAiDiag("Accessed None at " + site, o, frame));
        }

        void AiDiagRunaway()
        {
            if (_aiDiagRunaways >= AiDiagRunawayLimit) return;
            int depth = _runDepth < _frameStack.Length ? _runDepth : _frameStack.Length;
            for (int i = 0; i < depth; i++)
            {
                UEFrame f = _frameStack[i];
                if (f is null || !IsAiController(f.Object)) continue;
                _aiDiagRunaways++;
                UETrace.Info(FormatAiDiag($"runaway guard about to fire in {f.Object.Class.Name}.{f.Func?.Name}", f.Object, f));
                return;
            }
        }

        static string AiRef(object v) => v is UEObject r ? $"{r.GetProp(PK.Name)}({r.Class?.Name}{(r.Destroyed ? ",Destroyed" : "")})" : "None";

        internal static string FormatAiDiag(string why, UEObject o, UEFrame frame)
        {
            var sb = new StringBuilder("[AIDIAG] ").Append(why);
            sb.Append(" | controller ").Append(o.GetProp(PK.Name)).Append(" class ").Append(o.Class?.Name);
            sb.Append(" state '").Append(o.CurrentStateName).Append('\'');
            if (o.Destroyed) sb.Append(" Destroyed");
            sb.Append(" func ").Append(frame?.Func?.Name).Append(" cursor ").Append(frame?.Cursor);
            UEFrame sf = o.StateFrame;
            if (sf is not null) sb.Append(" stateFrame.func ").Append(sf.Func?.Name).Append(" stateFrame.cursor ").Append(sf.Cursor);
            foreach (string p in new[] { "Pawn", "KWPawn", "HPPawn", "MoveTarget", "GoalTarget" })
                sb.Append(' ').Append(p).Append('=').Append(AiRef(o.GetProp(p)));
            sb.Append(" | last Destroy/PawnDied/UnPossess: not tracked (a hook would cost on every call)");
            return sb.ToString();
        }
    }
}
