// HP3 (UE2) GUI per frame: the InteractionMaster's pre/post render passes (the script Process_PreRender / Process_PostRender
// events and the GUIController's native render), and the VM side of the GUI's ProcessDelegate / ProcessEvent.
// Source: HP3 Engine.dll / Core.dll disassembly with the decompile.
using System;
using System.Collections.Generic;
using UELib.Core;

namespace HP1.UEScript
{
    // UObject::ProcessDelegate / ProcessEvent on the game VM.
    public sealed class UE2GuiVmScript : IUE2GuiScript
    {
        readonly UEInterpreter interp;
        public UE2GuiVmScript(UEInterpreter interp) { this.interp = interp ?? throw new ArgumentNullException(nameof(interp)); }

        // The delegate at "__<Name>__Delegate": a bound object that IsPendingKill clears it to {None, None}; bound, the
        // object's function of the delegate's name, else this object's own function <Name> (FindFunctionChecked: a missing
        // one is appErrorf).
        // Original: Core.dll ?ProcessDelegate@UObject@@UAEXVFName@@PAUFScriptDelegate@@PAX2@Z [HP3 0x10120b30]
        public object Delegate(UEObject self, string name, params object[] args)
        {
            string prop = "__" + name + "__Delegate";
            var d = self.Props.Get(prop) as UEDelegate;
            var target = d?.Object as UEObject;
            if (target is not null && target.Destroyed) { self.Props.Put(prop, null); target = null; }
            return target is not null ? Call(target, d.FunctionName, args) : Call(self, name, args);
        }

        // ProcessEvent(FindFunctionChecked(Name), Parms).
        public object Event(UEObject self, string name, params object[] args) => Call(self, name, args);

        public bool IsProbing(UEObject self, string name) => UEInterpreter.IsProbing(self, name);

        // The host's audio device and clock: platform inputs; none attached is a loud failure.
        public Action<UEObject, object> Sound;
        public Func<double> Clock;
        public void InterfaceSound(UEObject actor, object sound)
            => (Sound ?? throw new NotSupportedException("UGUIController::PlayInterfaceSound: no audio device attached (HP3 audio is stage 6)"))(actor, sound);
        public double AppSeconds() => (Clock ?? throw new NotSupportedException("GUI appSeconds: no platform clock attached"))();

        // UObject::ProcessEvent runs nothing for an object that IsPendingKill (vtable +0x30) [HP3 Core 0x1012b600]
        object Call(UEObject o, string fn, object[] args)
        {
            if (o.Destroyed) return null;
            UFunction f = interp.FindEventFunction(o, fn)
                ?? throw new InvalidOperationException($"FindFunctionChecked: {o.Class?.Name}.{fn} not found (appErrorf)");
            return interp.Invoke(o, f, args);
        }
    }

    public static partial class UE2Gui
    {
        // Original: Engine.dll ?MasterProcessPreRender@UInteractionMaster@@QAEXPAVUCanvas@@@Z [HP3 thunk 0x10309a57, body 0x1042d3d0]
        public static void MasterProcessPreRender(UEObject master, UE2GuiCanvas cv, IUE2GuiScript script) => MasterRender(master, cv, script, false);
        // Original: Engine.dll ?MasterProcessPostRender@UInteractionMaster@@QAEXPAVUCanvas@@@Z [HP3 thunk 0x1030b5e6, body 0x1042d4f0]
        public static void MasterProcessPostRender(UEObject master, UE2GuiCanvas cv, IUE2GuiScript script) => MasterRender(master, cv, script, true);

        // For each of Client->Viewports: the script event Process_*Render(a copy of the viewport's LocalInteractions
        // (+0x5c), Canvas); then each GlobalInteractions entry with bNativeEvents and bVisible (+0x2c bits 8 and 2) gets the
        // native vtable +0x7c / +0x80 (UInteraction's body is empty, only UGUIController overrides it); then
        // Process_*Render(a copy of GlobalInteractions, Canvas). Client, the viewports and the entries are read unchecked.
        static void MasterRender(UEObject master, UE2GuiCanvas cv, IUE2GuiScript script, bool post)
        {
            string ev = post ? "Process_PostRender" : "Process_PreRender";
            UEObject client = O(master, "Client") ?? throw new NullReferenceException($"UInteractionMaster::{ev}: Client is None (read unchecked)");
            for (int i = 0; i < Viewports(client).Count; i++)
            {
                UEObject vp = Viewports(client)[i] as UEObject ?? throw new NullReferenceException($"UInteractionMaster::{ev}: Viewports({i}) is None");
                script.Event(master, ev, CopyList(vp.GetProp("LocalInteractions")), cv.Canvas);
            }
            for (int i = 0; master.GetProp("GlobalInteractions") is List<object> g && i < g.Count; i++)
            {
                UEObject it = g[i] as UEObject ?? throw new NullReferenceException($"UInteractionMaster::{ev}: GlobalInteractions({i}) is None");
                if (!B(it, "bNativeEvents") || !B(it, "bVisible")) continue;
                if (!UEInterpreter.ClassIsA(it.Class, "GUIController")) continue;   // UInteraction::NativePre/PostRender: ret 4
                if (post) NativePostRender(it, cv, script); else NativePreRender(it, cv, script);
            }
            script.Event(master, ev, CopyList(master.GetProp("GlobalInteractions")), cv.Canvas);
        }

        static List<object> Viewports(UEObject client) => client.GetProp(UE2GuiViewport.ClientViewports) as List<object>
            ?? throw new InvalidOperationException("UClient::Viewports: the client has no viewport list");
        static List<object> CopyList(object v) => v is List<object> l ? new List<object>(l) : new List<object>();
    }
}
