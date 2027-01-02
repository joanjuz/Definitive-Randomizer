using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace pk3DS.Core.Modding.Research;

public enum UsumMintState { NotInstalled, Installed, Incompatible, Modified }
public sealed record UsumMintInspection(UsumMintState State,string Detail,int PayloadOffset = -1);

/// <summary>Detached, nature-only Bag patch. All input bytes remain owned by the caller.</summary>
public static class UsumNatureMintPatch
{
    public const int TemplateBase = 0x18010;
    private const int MessageWord=0xC0, MarkerOffset=0x3c0, DigestOffset=0x3d0;
    private static readonly int[] Entries=[0,0,0x80,0x100];
    public static UsumMintInspection Inspect(byte[] bag,UsumNatureMintProfile profile)
    {
        var form=profile.Form;
        if(Convert.ToHexString(SHA256.HashData(bag))==profile.BagSha256)
            return new(UsumMintState.NotInstalled,"No instalado; Bag.cro coincide con el perfil.");
        int marker=bag.AsSpan().IndexOf("DGMINT1\0"u8);
        bool anchored=profile.BagSha256==form.BagSha256;
        if(marker<0)
        {
            // Another Bag.cro patch may coexist: the mint anchors, the original hook instructions and the CRO hashes decide.
            if(anchored&&UsumBagAnchors.MintAnchorsIntact(bag,form,out _)&&SitesOriginal(bag,form)&&HashesConsistent(bag))
                return new(UsumMintState.NotInstalled,"No instalado; Bag.cro tiene otras modificaciones que no afectan a las mentas.");
            return new(UsumMintState.Incompatible,"Bag.cro desconocido, ya modificado o de otra revisión."+
                (anchored&&!UsumBagAnchors.MintAnchorsIntact(bag,form,out string why)?" "+why:""));
        }
        int start=marker-MarkerOffset;
        try {
            if(start<0||start+0x400>bag.Length||bag.AsSpan(marker+8).IndexOf("DGMINT1\0"u8)>=0)
                throw new InvalidDataException("Marcador de mentas ambiguo o truncado.");
            byte[] expected=Payload(start,profile);
            if(!bag.AsSpan(start,DigestOffset).SequenceEqual(expected.AsSpan(0,DigestOffset))||
               !bag.AsSpan(start+DigestOffset+32,0x400-DigestOffset-32).SequenceEqual(expected.AsSpan(DigestOffset+32)))
                throw new InvalidDataException("El código, perfil o mapa de mentas cambió externamente.");
            for(int i=0;i<form.Sites.Length;i++)
                if(BitConverter.ToUInt32(bag,form.Sites[i])!=Branch(form.Sites[i],start+Entries[i],i<2))
                    throw new InvalidDataException("Uno de los hooks de mentas cambió externamente.");
            // The digest covers the whole Bag.cro as it was right after installing. A later, unrelated patch changes it;
            // that is accepted when every mint anchor is still intact.
            bool untouched=Digest(bag,start).AsSpan().SequenceEqual(bag.AsSpan(start+DigestOffset,32));
            if(!untouched&&!(anchored&&UsumBagAnchors.MintAnchorsIntact(bag,form,out _)))
                throw new InvalidDataException("Bag.cro tiene cambios posteriores a la instalación reconocida."+
                    (anchored&&!UsumBagAnchors.MintAnchorsIntact(bag,form,out string why)?" "+why:""));
            var checkedImage=(byte[])bag.Clone();
            if(!CroSegmentExpander.TryUpdateHashes(checkedImage,out string error)||!checkedImage.AsSpan().SequenceEqual(bag))
                throw new InvalidDataException("Integridad CRO incorrecta: "+error);
            return new(UsumMintState.Installed,"Instalado y reconocido · 21 mentas · naturaleza real."+
                (untouched?"":" Bag.cro tiene además otras modificaciones compatibles."),start);
        } catch(InvalidDataException ex){return new(UsumMintState.Modified,ex.Message);}
    }
    public static byte[] Prepare(byte[] bag,UsumNatureMintProfile profile)
    {
        var form=profile.Form;var state=Inspect(bag,profile);
        if(state.State==UsumMintState.Installed)return (byte[])bag.Clone();
        if(state.State!=UsumMintState.NotInstalled)throw new InvalidDataException(state.Detail);
        for(int i=0;i<form.Sites.Length;i++)
            if(form.Sites[i]+4>bag.Length||BitConverter.ToUInt32(bag,form.Sites[i])!=form.Originals[i])
                throw new InvalidDataException("Firma de Bag.cro no compatible en "+form.Sites[i].ToString("X"));
        if(!CroPatchSession.TryCreate(bag,out var session,out string error)||
           !session.TryAllocateRelocatableCode(0x400,"USUM nature mints v1",out var grant,out error)||
           !session.TryWriteCode(grant,Payload(checked((int)grant.Offset),profile),out error)||
           !session.TryBuildImage(out var result,out _,out error))
            throw new InvalidDataException("No se pudo preparar Bag.cro: "+error);
        int start=checked((int)grant.Offset);
        for(int i=0;i<form.Sites.Length;i++)BitConverter.GetBytes(Branch(form.Sites[i],start+Entries[i],i<2)).CopyTo(result,form.Sites[i]);
        Digest(result,start).CopyTo(result,start+DigestOffset);
        if(!CroSegmentExpander.TryUpdateHashes(result,out error))throw new InvalidDataException(error);
        var verify=Inspect(result,profile);
        if(verify.State!=UsumMintState.Installed)throw new InvalidDataException(verify.Detail);
        return result;
    }
    private static bool SitesOriginal(byte[] bag,Gen7MintForm form)
    {
        for(int i=0;i<form.Sites.Length;i++)if(form.Sites[i]+4>bag.Length||BitConverter.ToUInt32(bag,form.Sites[i])!=form.Originals[i])return false;
        return true;
    }
    private static bool HashesConsistent(byte[] bag)
    {
        var copy=(byte[])bag.Clone();
        return CroSegmentExpander.TryUpdateHashes(copy,out _)&&copy.AsSpan().SequenceEqual(bag);
    }
    private static byte[] Digest(byte[] bag,int start)
    {
        byte[] normalized=bag.AsSpan(0x80).ToArray();
        normalized.AsSpan(start+DigestOffset-0x80,32).Clear();
        return SHA256.HashData(normalized);
    }
    private static uint Branch(int from,int target,bool link)
    {
        int delta=checked(target-from-8);
        if((delta&3)!=0||delta is <-0x2000000 or >=0x2000000)throw new InvalidDataException("Salto ARM fuera de rango.");
        return (link?0xeb000000u:0xea000000u)|((uint)(delta>>2)&0xffffff);
    }
    private static byte[] Payload(int address,UsumNatureMintProfile profile)
    {
        byte[] result=UsumNatureMintPayload.Create();var form=profile.Form;
        for(int offset=0;offset<0x300;offset+=4){
            uint word=BitConverter.ToUInt32(result,offset);
            if((word&0x0e000000)!=0x0a000000)continue;
            int displacement=unchecked((int)(word<<8))>>6;
            int target=checked(TemplateBase+offset+8+displacement);
            if(target>=TemplateBase&&target<TemplateBase+result.Length)continue;
            uint relocated=(word&0xff000000)|(Branch(address+offset,form.Targets is null?target:form.Targets[target],false)&0xffffff);
            BitConverter.GetBytes(relocated).CopyTo(result,offset);
        }
        if(form.Literals is not null)for(int i=0;i<form.Literals.Length;i++)BitConverter.GetBytes(form.Literals[i]).CopyTo(result,0x300+4*i);
        // The message is the first free one of the Bag text: 0x100 plus this byte.
        if(result[MessageWord]!=0x9F)throw new InvalidDataException("La plantilla de mentas no tiene su mensaje en el sitio esperado.");
        result[MessageWord]=checked((byte)form.MessageId);
        if(profile.Moon&&form.Literals is null)foreach(int literal in new[]{0x300,0x308,0x310})
            BitConverter.GetBytes(BitConverter.ToUInt32(result,literal)+8).CopyTo(result,literal);
        for(int i=0;i<UsumNatureMintCatalog.Mints.Count;i++){
            var mint=UsumNatureMintCatalog.Mints[i];
            BitConverter.GetBytes((uint)mint.ItemId|((uint)mint.NatureId<<24)).CopyTo(result,0x340+4*i);
        }
        "DGMINT1\0"u8.CopyTo(result.AsSpan(MarkerOffset));
        BitConverter.GetBytes(form==Gen7MintForm.SunMoon?2:profile.Moon?1:0).CopyTo(result,MarkerOffset+8);
        return result;
    }
}
