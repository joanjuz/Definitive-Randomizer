#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using pk3DS.Core.Properties;

namespace pk3DS.Core.Modding.Research;

/// <summary>Validate the bounded native dependencies of mints, independently of unrelated game code.</summary>
public static class UsumMintCodeDataProfile
{
    public const int TmOffset=0x4BB98E,PidOffset=0x220668,AlwaysShinyOffset=0x2205CF;
    public const int TypeChartOffset=0x4BB558,ObedienceOffset=0x4C4644;

    public static void ValidateMemoryLayout(byte[] exheader,bool moon,bool sunMoon=false)
    {
        uint[] expected=sunMoon?[0x100000,0x496,0x4957A0,0x596000,0xA0,0x9FE88,0x636000,0x3D,0x3C430]:[0x100000,0x4BA,moon?0x4B99F8u:0x4B99F0u,0x5BA000,0xAD,0xAC948,0x667000,0x3D,0x3CD48];
        if(exheader.Length<0x40||Enumerable.Range(0,9).Any(i=>BitConverter.ToUInt32(exheader,0x10+(i/3)*0x10+(i%3)*4)!=expected[i]))
            throw new InvalidDataException("El mapa de memoria del exheader no coincide con las direcciones nativas acreditadas.");
    }
    // Historical table-normalization utility. It is NOT an installation gate;
    // Match/ValidateNativeDependencies intentionally do not call it.
    public static byte[] Normalize(byte[] input)
    {
        if(input.Length!=5914624)throw new InvalidDataException("Tamaño de ejecutable USUM desconocido.");
        for(int i=0;i<100;i++)if(BitConverter.ToUInt16(input,TmOffset+2*i) is <1 or >728)
            throw new InvalidDataException("La tabla de MT contiene movimientos fuera del perfil USUM acreditado.");
        bool vanilla=input.AsSpan(PidOffset,4).SequenceEqual(new byte[]{0x23,0,0xD4,0xE5});
        byte[] instructions=Resources.asm_mov;
        bool supported=input[PidOffset+2]==0xA0&&input[PidOffset+3]==0xE3&&Enumerable.Range(0,instructions.Length/4)
            .Any(i=>BitConverter.ToUInt16(instructions,i*4)>0&&BitConverter.ToUInt16(instructions,i*4+2)==BitConverter.ToUInt16(input,PidOffset));
        if(!vanilla&&!supported||input[AlwaysShinyOffset] is not (0x0A or 0xEA))
            throw new InvalidDataException("Instrucciones Shiny desconocidas; no se consideran compatibles con mentas.");
        byte[] code=(byte[])UsumMintIconLayout.NormalizeCode(input).Clone();
        if(input.AsSpan(TypeChartOffset,324).ToArray().Any(v=>v is not (0 or 2 or 4 or 8)))
            throw new InvalidDataException("Tabla de efectividad de tipos desconocida; solo se admiten valores 0, 2, 4 y 8.");
        _=Gen7Obedience.Read(input,true); // Includes the unchanged literal pointing at this six-byte table.
        code.AsSpan(TypeChartOffset,324).Clear();code.AsSpan(ObedienceOffset,6).Clear();
        code.AsSpan(TmOffset,200).Clear();code.AsSpan(PidOffset,4).Clear();code[AlwaysShinyOffset]=0;
        return code;
    }
    public static UsumNatureMintProfile? Match(byte[] code)
    {
        // Sun and Moon have the same native ranges: the title tells them apart, so either profile stands for both here.
        if(code.Length==Gen7MintForm.SunMoon.CodeLength)
        {string failure=NativeFailure(code,SunMoonMintNativeDependencies.Ranges,"Sol/Luna");return failure.Length==0?UsumNatureMintCatalog.SunMoonProfiles[0]:throw new InvalidDataException(failure);}
        if(code.Length!=5914624)return null;
        string[] failures=new string[2];
        for(int i=0;i<2;i++){
            failures[i]=NativeFailure(code,i==1);
            if(failures[i].Length==0)return UsumNatureMintCatalog.Profiles.Single(p=>p.Moon==(i==1));
        }
        throw new InvalidDataException(string.Join("\n",failures));
    }
    public static void ValidateNativeDependencies(byte[] code,UsumNatureMintProfile profile)
    {
        if(profile.Form==Gen7MintForm.Ultra){ValidateNativeDependencies(code,profile.Moon);return;}
        if(code.Length!=profile.Form.CodeLength)throw new InvalidDataException("Tamaño de code.bin de Sol/Luna descomprimido incompatible.");
        string failure=NativeFailure(code,SunMoonMintNativeDependencies.Ranges,"Sol/Luna");if(failure.Length!=0)throw new InvalidDataException(failure);
    }
    public static void ValidateNativeDependencies(byte[] code,bool moon)
    {
        if(code.Length!=5914624)throw new InvalidDataException("Tamaño de code.bin USUM descomprimido incompatible.");
        string failure=NativeFailure(code,moon);
        if(failure.Length!=0)throw new InvalidDataException(failure);
    }
    private static readonly (int Offset,int Length,string Sha256) ExpansionAbilityReader=(0x4B9C40,0x3C,"DF3B62EE9A3A56B4479EE8535A86F67ADFA310A176E3ADAAE4BE32D143147092");
    private static readonly System.Collections.Generic.HashSet<(int,int,string)> ExpansionRoutines=
    [
        (0x21CC08,0xA8,"06355E2F11A05A645F0296DA50B18F3CCC689D3A2A849F753E5F77B7AE2C3501"),
        (0x3AB044,0x368,"0F6A8D5E0D861EB3E9CDAE1AEC7FFC3A4F0633DE7862CD0709F3366EC0EE49FA"),(0x3AB04C,0x368,"C9121EAF3EE7C5E63539F7B2308D5CDCA675D3B1CA25E500355EC00A82FCC7B9"),
    ];
    private static string Hash(byte[] code,int offset,int length)=>Convert.ToHexString(SHA256.HashData(code.AsSpan(offset,length)));
    private static string NativeFailure(byte[] code,bool moon)=>NativeFailure(code,UsumMintNativeDependencies.Profiles[moon?1:0],moon?"UM":"US");
    private static string NativeFailure(byte[] code,UsumMintNativeDependencies.Range[] profile,string game)
    {
        var failed=profile.Where(range=>Convert.ToHexString(SHA256.HashData(code.AsSpan(range.Offset,range.Length)))!=range.Sha256).ToArray();
        // Two routines of the USUM Expansion with the same contract: the loader of personal data accepts more species, and the reader of its
        // fields gets the three Abilities from a nine-bit reader of its own. Nature and stats are read by the original instructions.
        if(failed.Length!=0&&Hash(code,ExpansionAbilityReader.Offset,ExpansionAbilityReader.Length)==ExpansionAbilityReader.Sha256)
            failed=failed.Where(range=>!ExpansionRoutines.Contains((range.Offset,range.Length,Hash(code,range.Offset,range.Length)))).ToArray();
        if(failed.Length==0)return "";
        var first=failed[0];
        // The count tells a targeted change (a few routines) from a compressed, encrypted or foreign
        // executable (every range). Functional mints never write these routines, so this is never
        // an "already installed" state. Every caller validates before writing anything.
        return $"Dependencia de mentas {game} no acreditada: {first.Name}, code.bin 0x{first.Offset:X}–0x{first.Offset+first.Length-1:X} (dirección nativa 0x{first.Offset+0x100000:X}). La implementación, instrucciones o referencias de esta dependencia cambiaron; no se instala. "+
            $"Difieren {failed.Length} de {profile.Length} dependencias y esta es la primera"+(failed.Length==profile.Length?": el code.bin no es un ejecutable descomprimido de este juego.":"; el resto del ejecutable no se compara.")+
            " No corresponde a mentas ya instaladas, que no modifican esas rutinas. Solo se bloquean las mentas: el resto del proyecto puede editarse y reconstruirse, y no se modificó ningún archivo.";
    }
}
