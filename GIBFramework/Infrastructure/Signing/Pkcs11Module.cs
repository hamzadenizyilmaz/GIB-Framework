using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace GIBFramework.Infrastructure.Signing;

public sealed class Pkcs11Exception(string function, uint code) : CryptographicException($"PKCS#11 {function} başarısız (0x{code:X8}).")
{
    public uint Code { get; } = code;
}

public sealed record Pkcs11Token(uint Slot, string Label, string Manufacturer, string Model, string Serial);

public sealed unsafe class Pkcs11Module : IDisposable
{
    private const uint Ok = 0;
    private const uint AlreadyInitialized = 0x191;
    private const uint AlreadyLoggedIn = 0x100;
    private const uint UserPin = 1;
    private const uint ContextPin = 2;
    private const uint ObjectCertificate = 1;
    private const uint ObjectPrivateKey = 3;
    private const uint AttributeClass = 0x000;
    private const uint AttributeValue = 0x011;
    private const uint AttributeId = 0x102;
    private const uint AttributeAlwaysAuthenticate = 0x202;
    private const uint MechanismRsaPkcs = 0x0001;
    private const uint MechanismEcdsa = 0x1041;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Attribute
    {
        public uint Type;
        public void* Value;
        public uint Length;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Mechanism
    {
        public uint Type;
        public void* Parameter;
        public uint Length;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct InitializeArguments
    {
        public nint CreateMutex, DestroyMutex, LockMutex, UnlockMutex;
        public uint Flags;
        public nint Reserved;
    }

    private readonly nint _library;
    private readonly nint* _functions;
    private readonly bool _finalize;

    public Pkcs11Module(string libraryPath)
    {
        if (!Path.IsPathFullyQualified(libraryPath) || !File.Exists(libraryPath))
            throw new DomainException("SIGN_PKCS11_LIBRARY", "PKCS#11 kitaplığı bulunamadı. Signing:Modules altındaki LibraryPath tam yol olmalıdır.");
        try
        {
            _library = NativeLibrary.Load(libraryPath);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            throw new DomainException("SIGN_PKCS11_LIBRARY", "PKCS#11 kitaplığı yüklenemedi. 64 bit sürümünün kurulu olduğunu doğrulayın.");
        }

        if (!NativeLibrary.TryGetExport(_library, "C_GetFunctionList", out var entry))
        {
            NativeLibrary.Free(_library);
            throw new DomainException("SIGN_PKCS11_LIBRARY", "Dosya bir PKCS#11 kitaplığı değil (C_GetFunctionList yok).");
        }

        void* list;
        Check("C_GetFunctionList", ((delegate* unmanaged[Cdecl]<void**, uint>)entry)(&list));
        _functions = (nint*)((byte*)list + 2);
        _finalize = Initialize();
    }

    internal Pkcs11Module(nint functionList)
    {
        _functions = (nint*)((byte*)functionList + 2);
        _finalize = Initialize();
    }

    private bool Initialize()
    {
        var arguments = new InitializeArguments { Flags = 2 };
        var result = ((delegate* unmanaged[Cdecl]<void*, uint>)_functions[0])(&arguments);
        if (result != AlreadyInitialized) Check("C_Initialize", result);
        return result == Ok;
    }

    public IReadOnlyList<Pkcs11Token> Tokens()
    {
        var getSlots = (delegate* unmanaged[Cdecl]<byte, uint*, uint*, uint>)_functions[4];
        uint count = 0;
        Check("C_GetSlotList", getSlots(1, null, &count));
        if (count == 0) return [];
        var slots = new uint[count];
        fixed (uint* pointer = slots) Check("C_GetSlotList", getSlots(1, pointer, &count));
        var tokens = new List<Pkcs11Token>();
        var info = stackalloc byte[160];
        foreach (var slot in slots.Take((int)count))
        {
            if (((delegate* unmanaged[Cdecl]<uint, void*, uint>)_functions[6])(slot, info) != Ok) continue;
            tokens.Add(new Pkcs11Token(slot, Text(info, 32), Text(info + 32, 32), Text(info + 64, 16), Text(info + 80, 16)));
        }

        return tokens;
    }

    public uint OpenSession(uint slot, string? pin)
    {
        uint session;
        Check("C_OpenSession", ((delegate* unmanaged[Cdecl]<uint, uint, void*, void*, uint*, uint>)_functions[12])(slot, 4, null, null, &session));
        if (pin is null) return session;
        try
        {
            Login(session, UserPin, pin);
        }
        catch
        {
            CloseSession(session);
            throw;
        }

        return session;
    }

    public void CloseSession(uint session) => _ = ((delegate* unmanaged[Cdecl]<uint, uint>)_functions[13])(session);

    private void Login(uint session, uint user, string pin)
    {
        var bytes = Encoding.UTF8.GetBytes(pin);
        try
        {
            fixed (byte* pointer = bytes)
            {
                var result = ((delegate* unmanaged[Cdecl]<uint, uint, byte*, uint, uint>)_functions[18])(session, user, pointer, (uint)bytes.Length);
                if (result != AlreadyLoggedIn) Check("C_Login", result);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public IReadOnlyList<(X509Certificate2 Certificate, byte[] Id)> Certificates(uint session)
    {
        var found = new List<(X509Certificate2, byte[])>();
        foreach (var handle in Find(session, ObjectCertificate, null))
        {
            var value = Read(session, handle, AttributeValue);
            if (value is not { Length: > 0 }) continue;
            try
            {
                found.Add((X509CertificateLoader.LoadCertificate(value), Read(session, handle, AttributeId) ?? []));
            }
            catch (CryptographicException)
            {
                // Kartta okunamayan bir nesne, öteki sertifikaların listelenmesini engellemez.
            }
        }

        return found;
    }

    public uint? PrivateKey(uint session, byte[] id) => Find(session, ObjectPrivateKey, id) is [var handle, ..] ? handle : null;

    public byte[] SignHash(uint session, uint key, byte[] input, bool ecdsa, string? pin)
    {
        var authenticate = pin is not null && Read(session, key, AttributeAlwaysAuthenticate) is [not 0];
        var mechanism = new Mechanism { Type = ecdsa ? MechanismEcdsa : MechanismRsaPkcs };
        Check("C_SignInit", ((delegate* unmanaged[Cdecl]<uint, void*, uint, uint>)_functions[42])(session, &mechanism, key));
        if (authenticate) Login(session, ContextPin, pin!);
        var output = new byte[1024];
        var length = (uint)output.Length;
        fixed (byte* data = input)
        fixed (byte* signature = output)
        {
            Check("C_Sign", ((delegate* unmanaged[Cdecl]<uint, byte*, uint, byte*, uint*, uint>)_functions[43])(session, data, (uint)input.Length, signature, &length));
        }

        return output[..(int)length];
    }

    private List<uint> Find(uint session, uint objectClass, byte[]? id)
    {
        var handles = new List<uint>();
        fixed (byte* idPointer = id)
        {
            var template = stackalloc Attribute[2];
            template[0] = new Attribute { Type = AttributeClass, Value = &objectClass, Length = sizeof(uint) };
            template[1] = new Attribute { Type = AttributeId, Value = idPointer, Length = (uint)(id?.Length ?? 0) };
            Check("C_FindObjectsInit", ((delegate* unmanaged[Cdecl]<uint, void*, uint, uint>)_functions[26])(session, template, id is null ? 1u : 2u));
            try
            {
                while (handles.Count < 200)
                {
                    uint handle, count;
                    Check("C_FindObjects", ((delegate* unmanaged[Cdecl]<uint, uint*, uint, uint*, uint>)_functions[27])(session, &handle, 1, &count));
                    if (count == 0) break;
                    handles.Add(handle);
                }
            }
            finally
            {
                _ = ((delegate* unmanaged[Cdecl]<uint, uint>)_functions[28])(session);
            }
        }

        return handles;
    }

    private byte[]? Read(uint session, uint handle, uint type)
    {
        var read = (delegate* unmanaged[Cdecl]<uint, uint, void*, uint, uint>)_functions[24];
        var attribute = new Attribute { Type = type };
        if (read(session, handle, &attribute, 1) != Ok || attribute.Length is uint.MaxValue or > 64 * 1024) return null;
        var value = new byte[attribute.Length];
        fixed (byte* pointer = value)
        {
            attribute.Value = pointer;
            return read(session, handle, &attribute, 1) == Ok ? value : null;
        }
    }

    private static string Text(byte* value, int length) => Encoding.UTF8.GetString(value, length).TrimEnd(' ', '\0');

    private static void Check(string function, uint result)
    {
        if (result != Ok) throw new Pkcs11Exception(function, result);
    }

    public void Dispose()
    {
        if (_finalize) _ = ((delegate* unmanaged[Cdecl]<void*, uint>)_functions[1])(null);
        if (_library != 0) NativeLibrary.Free(_library);
    }
}
