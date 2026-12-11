using Android.Content;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using System.Text;

namespace GimDvr.AndroidApp;

// Only the server session ticket is persisted; account passwords are never saved.
sealed class SessionVault(Context context):INativeSessionStore
{
    const string Alias="gimdvr.native.session.v2";
    static readonly object KeyGate=new();
    readonly ISharedPreferences preferences=context.GetSharedPreferences("native-session",FileCreationMode.Private)!;
    ISecretKey Key()
    {
        lock(KeyGate)
        {
        using var store=KeyStore.GetInstance("AndroidKeyStore")!;store.Load(null);
        if(store.GetKey(Alias,null) is ISecretKey existing)return existing;
        using var generator=KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes,"AndroidKeyStore")!;
        using var spec=new KeyGenParameterSpec.Builder(Alias,KeyStorePurpose.Encrypt|KeyStorePurpose.Decrypt).SetBlockModes(KeyProperties.BlockModeGcm).SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone).SetRandomizedEncryptionRequired(true).Build();
        generator.Init(spec);return generator.GenerateKey()!;
        }
    }
    public string? Read()
    {
        try
        {
            var saved=preferences.GetString("ticket",null);if(saved is null)return null;
            var parts=saved.Split('.');if(parts.Length!=2)throw new InvalidDataException();
            var iv=Convert.FromBase64String(parts[0]);if(iv.Length!=12)throw new InvalidDataException();
            using var cipher=Cipher.GetInstance("AES/GCM/NoPadding")!;using var parameters=new GCMParameterSpec(128,iv);using var key=Key();cipher.Init(CipherMode.DecryptMode,key,parameters);
            var plain=cipher.DoFinal(Convert.FromBase64String(parts[1]))!;
            try{return Encoding.UTF8.GetString(plain);}finally{Array.Clear(plain);}
        }
        catch{Clear();return null;}
    }
    public void Write(string value)
    {
        using var cipher=Cipher.GetInstance("AES/GCM/NoPadding")!;using var key=Key();cipher.Init(CipherMode.EncryptMode,key);
        var plain=Encoding.UTF8.GetBytes(value);
        try{var encrypted=cipher.DoFinal(plain)!;if(!preferences.Edit()!.PutString("ticket",Convert.ToBase64String(cipher.GetIV()!)+"."+Convert.ToBase64String(encrypted))!.Commit())throw new IOException("บันทึกการเข้าสู่ระบบไม่สำเร็จ กรุณาลองใหม่");}
        finally{Array.Clear(plain);}
    }
    public void Clear(){if(!preferences.Edit()!.Remove("ticket")!.Commit())throw new IOException("ล้างการเข้าสู่ระบบไม่สำเร็จ กรุณาลองใหม่");}
}
