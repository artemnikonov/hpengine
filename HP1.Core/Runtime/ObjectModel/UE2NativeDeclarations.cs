// HP3 NATIVE PROPERTY DECLARATIONS (D-93): properties a native class registers in its StaticConstructor instead of a
// script class. UStruct::SerializeTaggedProperties finds them through the same PropertyLink as script properties, so
// they are built here as the same declaration objects (UELib UClass/UStruct/UProperty, in registration order) and read
// by UETaggedProperties unchanged.
//
// Shipped HP3 data (ru_ea, every package): UStaticMesh is the only class without a script class whose objects carry
// tags, besides eleven UnrealEd option objects (UnrealEd.TexAligner*/Options*, editor only, not declared here).
using System;
using System.Reflection;
using UELib.Core;
using UELib.Flags;

namespace HP1.Core
{
    public static class UE2NativeDeclarations
    {

        static readonly PropertyInfo _children = typeof(UStruct).GetProperty("Children", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UClass, UClass> _staticMesh = new();

        // Original: Engine.dll ?StaticConstructor@UStaticMesh@@QAEXXZ [HP3 0x10509070]
        // Registered, in this order (the names are unique, so the order in PropertyLink decides nothing for a tag
        // lookup by name; it is not established here). Flags are the words the constructor pushes:
        //   BoolProperty UseSimpleLineCollision +0x140 flags 1, UseSimpleBoxCollision +0x144 flags 1,
        //   UseSimpleKarmaCollision +0x14c flags 1, UseVertexColor +0x148 flags 1,
        //   struct StaticMeshMaterial (size 0xc): ObjectProperty Material +0 flags 1, BoolProperty EnableCollision +4 flags 1,
        //   ArrayProperty Materials +0x108 flags 0x41, Inner = StructProperty flags 1 of StaticMeshMaterial.
        // The constructor then writes the class defaults: UseSimpleBoxCollision = 1, UseSimpleKarmaCollision = 1,
        // UseSimpleLineCollision = 0, UseVertexColor = 0 [0x10509373..0x10509388] (StaticMeshDefaults).
        public static UClass StaticMesh(UClass coreObject)
            => _staticMesh.GetValue(coreObject ?? throw new ArgumentNullException(nameof(coreObject)), sup =>
            {
                var material = Struct(new UStruct(), "StaticMeshMaterial", null,
                    Prop(new UObjectProperty(), "Material", 0x1),
                    Prop(new UBoolProperty(), "EnableCollision", 0x1));
                var inner = Prop(new UStructProperty { Struct = material }, "StructProperty0", 0x1);
                return Struct(new UClass(), "StaticMesh", sup,
                    Prop(new UBoolProperty(), "UseSimpleLineCollision", 0x1),
                    Prop(new UBoolProperty(), "UseSimpleBoxCollision", 0x1),
                    Prop(new UBoolProperty(), "UseSimpleKarmaCollision", 0x1),
                    Prop(new UBoolProperty(), "UseVertexColor", 0x1),
                    Prop(new UArrayProperty { InnerProperty = inner }, "Materials", 0x41));
            });

        // The defaults the constructor writes into the class default object (a tag overrides them).
        public const bool StaticMeshDefaultUseSimpleBoxCollision = true, StaticMeshDefaultUseSimpleKarmaCollision = true;

        static T Prop<T>(T p, string name, ulong flags) where T : UProperty
        {
            p.Name = new UName(name);
            p.ArrayDim = 1;
            p.PropertyFlags = new UnrealFlags<PropertyFlag>(flags);
            return p;
        }

        static T Struct<T>(T s, string name, UStruct super, params UProperty[] fields) where T : UStruct
        {
            if (_children is null) throw new MissingMemberException("UELib UStruct.Children (native declarations)");
            s.Name = new UName(name);
            s.Super = super;
            for (int i = 0; i < fields.Length; i++)
            {
                fields[i].Outer = s;
                fields[i].NextField = i + 1 < fields.Length ? fields[i + 1] : null;
                if (fields[i] is UArrayProperty a) a.InnerProperty.Outer = fields[i];
            }
            _children.SetValue(s, fields[0]);
            return s;
        }
    }
}
