using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NX;

/// <summary>
/// The starter choice in Postwick shows three placed Pokémon (zone 0 of <c>a_0101.bin</c> in the resident placement pack), separate
/// from the gifts that are handed over. When the gifts change, those three models follow them, as pkNX does (EditorSWSH.UpdateStarters,
/// GPL-3.0): gift 0 → critter 3, gift 3 → critter 1, gift 4 → critter 2. Only those three scalar fields are written in place.
/// </summary>
public static class SwordShieldStarterModels
{
    public const string Area="a_0101.bin";
    private static readonly (int Gift,int Critter)[] Pairs=[(0,3),(3,1),(4,2)];
    private static readonly int[] Vanilla=[810,813,816];

    /// <summary>Species and form of the three starter gifts (entries 0, 3 and 4 of add_poke.bin).</summary>
    public static (int Species,int Form)[] Gifts(byte[] addPoke)
    {
        var fb=new SwitchFlatBuffer(addPoke);var gifts=fb.Tables(fb.Root,0,true);if(gifts.Length<5)throw new InvalidDataException("Regalos incompatibles: faltan los iniciales.");
        return Pairs.Select(p=>{int s=fb.Field(gifts[p.Gift],9,4);if(s<0)throw new InvalidDataException("Inicial sin especie.");int f=fb.Field(gifts[p.Gift],1,1);return (fb.I32(s),f<0?0:fb.Data[f]);}).ToArray();
    }

    /// <summary>The three model species currently placed in the starter scene.</summary>
    public static int[] Models(byte[] placement)
    {
        var (fb,critters)=Open(placement);return Pairs.Select(p=>fb.I32(fb.Field(critters[p.Critter],2,4))).ToArray();
    }

    /// <summary>Placement with the starter models following the gifts. Returns the same bytes when they already match.</summary>
    public static byte[] Sync(byte[] placement,byte[] addPoke)
    {
        var gifts=Gifts(addPoke);var pack=new SwitchGfPack(placement);int member=pack.Find(Area);
        var (fb,critters)=Open(placement);bool changed=false;
        for(int i=0;i<Pairs.Length;i++)
        {
            int table=critters[Pairs[i].Critter];int species=fb.Field(table,2,4);
            if(fb.I32(species)!=gifts[i].Species){BinaryPrimitives.WriteUInt32LittleEndian(fb.Data.AsSpan(species),(uint)gifts[i].Species);changed=true;}
            // The vanilla scene stores no form (base model). A form is written only where the field exists; otherwise the base model shows.
            int form=fb.Field(table,3,4);
            if(form>=0&&fb.I32(form)!=gifts[i].Form){BinaryPrimitives.WriteUInt32LittleEndian(fb.Data.AsSpan(form),(uint)gifts[i].Form);changed=true;}
        }
        if(!changed)return placement;
        var output=pack.Rewrite(new System.Collections.Generic.Dictionary<int,byte[]>{[member]=fb.Data});
        if(!Models(output).SequenceEqual(gifts.Select(g=>g.Species)))throw new InvalidDataException("Los modelos de los iniciales no superaron la reapertura.");
        return output;
    }

    private static (SwitchFlatBuffer Fb,int[] Critters) Open(byte[] placement)
    {
        var pack=new SwitchGfPack(placement);int member=pack.Find(Area);if(member<0)throw new InvalidDataException("Falta "+Area+" en la colocación.");
        var fb=new SwitchFlatBuffer(pack.Read(member));var zones=fb.Tables(fb.Root,0,true);if(zones.Length==0)throw new InvalidDataException("Zona de los iniciales vacía.");
        var critters=fb.Tables(zones[0],2,true);if(critters.Length<4||Pairs.Any(p=>fb.Field(critters[p.Critter],2,4)<0))throw new InvalidDataException("Escena de los iniciales incompatible.");
        return (fb,critters);
    }

    /// <summary>True when the scene still shows the original three starters in the expected slots (sanity check of the layout).</summary>
    public static bool IsVanilla(byte[] placement)=>Models(placement).SequenceEqual(Vanilla);
}
