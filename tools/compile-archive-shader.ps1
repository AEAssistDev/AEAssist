param(
    [Parameter(Mandatory=$true)][string]$Source,
    [Parameter(Mandatory=$true)][string]$Destination
)
$ErrorActionPreference = 'Stop'

# Use the Windows D3D compiler at build time, without requiring fxc.exe on PATH.
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;

public static class ArchiveShaderBuild
{
    [ComImport, Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IBlob
    {
        [PreserveSig] IntPtr GetBufferPointer();
        [PreserveSig] UIntPtr GetBufferSize();
    }

    [DllImport("d3dcompiler_47.dll", ExactSpelling = true, CharSet = CharSet.Ansi)]
    private static extern int D3DCompile(byte[] data, UIntPtr length, string name,
        IntPtr defines, IntPtr include, string entry, string profile, uint flags1, uint flags2,
        out IBlob code, out IBlob errors);

    public static void Compile(string source, string target)
    {
        var data = File.ReadAllBytes(source);
        IBlob code = null, errors = null;
        try
        {
            int hr = D3DCompile(data, (UIntPtr)data.Length, Path.GetFileName(source),
                IntPtr.Zero, IntPtr.Zero, "main", "cs_5_0", 0, 0, out code, out errors);
            if (hr < 0)
                throw new InvalidOperationException(errors == null ? hr.ToString("X") :
                    Marshal.PtrToStringAnsi(errors.GetBufferPointer()));

            var result = new byte[checked((int)code.GetBufferSize().ToUInt64())];
            Marshal.Copy(code.GetBufferPointer(), result, 0, result.Length);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllBytes(target, result);
        }
        finally
        {
            if (code != null) Marshal.ReleaseComObject(code);
            if (errors != null) Marshal.ReleaseComObject(errors);
        }
    }
}
'@
[ArchiveShaderBuild]::Compile([IO.Path]::GetFullPath($Source), [IO.Path]::GetFullPath($Destination))
