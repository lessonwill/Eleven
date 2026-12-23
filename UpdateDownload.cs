using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Eleven;

internal sealed partial record ElevenRelease
{
    internal const string ZipName = "Eleven-Portable-x64.zip";
    const string SumsName = "SHA256SUMS.txt";
    internal const long MaxZip = 256L * 1024 * 1024;
    internal sealed record Asset(string Name, long Size, string Hash);
    internal sealed record Assets(Asset Zip, Asset Sums);
    internal Assets? Package {get; private init;}

    static Assets? ReadPackage(JsonElement root)
    {
        if(!root.TryGetProperty("assets",out var assets) || assets.ValueKind!=JsonValueKind.Array)return null;
        Asset? zip=null, sums=null;
        foreach(var item in assets.EnumerateArray())
        {
            if(item.ValueKind!=JsonValueKind.Object)continue;
            string Field(string key)=>item.TryGetProperty(key,out var val) && val.ValueKind==JsonValueKind.String ? val.GetString()! : "";
            string name=Field("name");
            if(name!=ZipName && name!=SumsName)continue;
            string digest=Field("digest");
            if(Field("state")!="uploaded" || !Regex.IsMatch(digest,@"\Asha256:[a-fA-F0-9]{64}\z")
                || !item.TryGetProperty("size",out var length) || length.ValueKind!=JsonValueKind.Number
                || !length.TryGetInt64(out long size) || size<=0 || size>(name==ZipName?MaxZip:65536))return null;
            ref Asset? target=ref (name==ZipName?ref zip:ref sums);
            if(target!=null)return null;
            target=new(name,size,digest[7..]);
        }
        return zip!=null && sums!=null ? new(zip,sums) : null;
    }

    static readonly HttpClient Downloads=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        { Timeout=Timeout.InfiniteTimeSpan };
    internal static bool ApprovedHost(Uri uri)=>uri.IsAbsoluteUri && uri.Scheme==Uri.UriSchemeHttps &&
        uri.IsDefaultPort && uri.UserInfo=="" &&
        uri.IdnHost is "github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com";

    async Task Download(Asset asset,Stream output,IProgress<int>? progress,CancellationToken token)
    {
        var url=new Uri($"https://github.com/lessonwill/Eleven/releases/download/{Uri.EscapeDataString(Tag)}/{asset.Name}");
        for(int redirects=0;redirects<=4 && ApprovedHost(url);redirects++)
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,url);
            request.Headers.UserAgent.ParseAdd("Eleven/"+Installed);
            using var response=await Downloads.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is Uri location)
            {
                url=new Uri(url,location);
                continue;
            }
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength is long length && length!=asset.Size)throw new InvalidDataException();
            await using var input=await response.Content.ReadAsStreamAsync(token);
            await CopyVerified(input,output,asset,progress,token);
            return;
        }
        throw new InvalidDataException();
    }

    internal static async Task CopyVerified(Stream input,Stream output,Asset asset,IProgress<int>? progress,CancellationToken token)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer=new byte[81920];
        long total=0;
        int percent=-1;
        while(true)
        {
            int count=await input.ReadAsync(buffer,token);
            if(count==0)break;
            total+=count;
            if(total>asset.Size)throw new InvalidDataException();
            hash.AppendData(buffer,0,count);
            await output.WriteAsync(buffer.AsMemory(0,count),token);
            int next=(int)(100*total/asset.Size);
            if(percent!=next){percent=next;progress?.Report(next);}
        }
        if(total!=asset.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(asset.Hash,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }

    internal static void VerifyManifest(string text,Asset zip)
    {
        var matches=text.Split('\n').Select(line=>line.TrimEnd('\r'))
            .Where(line=>line.EndsWith("  "+ZipName,StringComparison.Ordinal)).ToArray();
        if(matches.Length!=1 || !matches[0].Equals(zip.Hash+"  "+ZipName,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }

    internal async Task DownloadAsync(string file,IProgress<int>? progress,CancellationToken token)
    {
        var assets=Package??throw new InvalidDataException();
        using var manifest=new MemoryStream();
        await Download(assets.Sums,manifest,null,token);
        VerifyManifest(Encoding.ASCII.GetString(manifest.ToArray()),assets.Zip);
        await using var target=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
        await Download(assets.Zip,target,progress,token);
    }
}
