using Android.Content;
namespace GimDvr.AndroidApp;
public sealed partial class DvrApi
{
    public DvrApi(Context context):this(new SessionVault(context.ApplicationContext!)){}
}
