using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace CapsLockLite
{
    /// <summary>One HTTP response returned by the GitHub-only transport.</summary>
    internal sealed class GitHubHttpResponse
    {
        public int StatusCode { get; set; }
        public byte[] Bytes { get; set; }
        public string ETag { get; set; }
        public long RateLimitRemaining { get; set; }
        public long RateLimitResetUnix { get; set; }
        public string RetryAfter { get; set; }

        public GitHubHttpResponse()
        {
            StatusCode = 200;
            Bytes = new byte[0];
            ETag = "";
            RateLimitRemaining = -1;
            RateLimitResetUnix = 0;
            RetryAfter = "";
        }

        public string Text
        {
            get { return Encoding.UTF8.GetString(Bytes ?? new byte[0]); }
        }
    }

    internal class GitHubHttpException : Exception
    {
        public int StatusCode { get; private set; }

        public GitHubHttpException(int statusCode, string message) : base(message)
        {
            StatusCode = statusCode;
        }
    }

    internal sealed class GitHubRateLimitException : GitHubHttpException
    {
        public long ResetAtUnix { get; private set; }

        public GitHubRateLimitException(int statusCode, long resetAtUnix, string message)
            : base(statusCode, message)
        {
            ResetAtUnix = resetAtUnix;
        }
    }

    /// <summary>
    /// Narrow HTTPS transport for GitHub API, raw.githubusercontent.com and the
    /// jsDelivr GitHub CDN fallback used by the plugin market. It refuses other
    /// hosts, caps response bytes, supports conditional ETag requests and reports
    /// anonymous API rate limits explicitly so the market can use its cache
    /// instead of retrying in a loop.
    /// </summary>
    internal static class GitHubHttp
    {
        private const string VersionHeader = "2022-11-28";

        /// <summary>Test seam; receives the request URL and headers, returns the response.</summary>
        internal static Func<string, Dictionary<string, string>, GitHubHttpResponse> TestFetcher;

        internal static bool IsAllowedUrl(string url)
        {
            Uri uri;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
            if (uri.Port != 443) return false;
            string host = uri.Host.ToLowerInvariant();
            if (host == "api.github.com")
                return uri.AbsolutePath.StartsWith("/", StringComparison.Ordinal);
            if (host == "raw.githubusercontent.com")
                return uri.AbsolutePath.StartsWith("/", StringComparison.Ordinal);
            if (host == "gcore.jsdelivr.net" || host == "testingcf.jsdelivr.net")
                return uri.AbsolutePath.StartsWith("/gh/", StringComparison.Ordinal);
            return false;
        }

        internal static GitHubHttpResponse Get(string url, string accept, string ifNoneMatch,
            int timeoutMs, int maxBytes)
        {
            if (!IsAllowedUrl(url)) throw new InvalidOperationException("只允许访问 GitHub 官方 HTTPS 地址。");
            if (maxBytes <= 0) throw new ArgumentOutOfRangeException("maxBytes");

            Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            headers["User-Agent"] = "CapsLockLite/" + AppInfo.Version;
            if (!string.IsNullOrEmpty(accept)) headers["Accept"] = accept;
            if (!string.IsNullOrEmpty(ifNoneMatch)) headers["If-None-Match"] = ifNoneMatch;

            Func<string, Dictionary<string, string>, GitHubHttpResponse> test = TestFetcher;
            GitHubHttpResponse response = null;
            // One bounded retry for transport-level failures (timeout, DNS, TLS reset).
            // HTTP error statuses such as 404/403 are final responses and are never retried;
            // rate-limit responses are handled explicitly by the caller's cache fallback.
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    if (test != null)
                    {
                        response = test(url, headers);
                        if (response == null) throw new GitHubHttpException(0, "测试响应为空。");
                        if (response.Bytes == null) response.Bytes = new byte[0];
                    }
                    else
                    {
                        response = Send(url, headers, timeoutMs, maxBytes);
                    }
                    break;
                }
                catch (GitHubRateLimitException) { throw; }
                catch (GitHubHttpException ex)
                {
                    if (ex.StatusCode != 0 || attempt >= 1) throw;
                    Thread.Sleep(150);
                }
            }
            if (response == null) throw new GitHubHttpException(0, "GitHub 请求未返回响应。");
            if (response.Bytes != null && response.Bytes.Length > maxBytes)
                throw new GitHubHttpException(0, "GitHub 响应超过大小上限。");
            if (response.StatusCode == 304) return response;
            if (response.StatusCode == 429 || (response.StatusCode == 403
                && (response.RateLimitRemaining == 0 || !string.IsNullOrEmpty(response.RetryAfter))))
            {
                throw RateLimit(response);
            }
            if (response.StatusCode < 200 || response.StatusCode >= 300)
            {
                string reason = response.StatusCode == 404 ? "资源不存在" : "HTTP " + response.StatusCode;
                throw new GitHubHttpException(response.StatusCode, "GitHub 请求失败：" + reason);
            }
            return response;
        }

        private static GitHubRateLimitException RateLimit(GitHubHttpResponse response)
        {
            long reset = response.RateLimitResetUnix;
            if (reset <= 0 && !string.IsNullOrEmpty(response.RetryAfter))
            {
                int seconds;
                if (int.TryParse(response.RetryAfter, out seconds) && seconds > 0)
                    reset = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + seconds;
            }
            string when = reset > 0 ? "，预计重置时间：" + DateTimeOffset.FromUnixTimeSeconds(reset).ToLocalTime().ToString("HH:mm") : "";
            return new GitHubRateLimitException(response.StatusCode, reset,
                "GitHub API 请求已达速率限制" + when + "。请稍后刷新，当前显示本地缓存。");
        }

        private static GitHubHttpResponse Send(string url, Dictionary<string, string> headers,
            int timeoutMs, int maxBytes)
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.Timeout = timeoutMs;
            request.ReadWriteTimeout = timeoutMs;
            request.AllowAutoRedirect = false;
            request.KeepAlive = true;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.UserAgent = headers["User-Agent"];
            try
            {
                // The market fetches independent plugins in parallel; the .NET Framework
                // default of two connections per host would serialize them again.
                ServicePoint servicePoint = request.ServicePoint;
                if (servicePoint != null)
                {
                    if (servicePoint.ConnectionLimit < 8) servicePoint.ConnectionLimit = 8;
                    servicePoint.Expect100Continue = false;
                }
            }
            catch { }
            if (headers.ContainsKey("Accept")) request.Accept = headers["Accept"];
            if (headers.ContainsKey("If-None-Match")) request.Headers[HttpRequestHeader.IfNoneMatch] = headers["If-None-Match"];
            if (url.StartsWith("https://api.github.com/", StringComparison.OrdinalIgnoreCase))
                request.Headers["X-GitHub-Api-Version"] = VersionHeader;
            try
            {
                using (WebResponse raw = request.GetResponse())
                {
                    return ReadResponse((HttpWebResponse)raw, maxBytes);
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse raw = ex.Response as HttpWebResponse;
                if (raw == null)
                {
                    throw new GitHubHttpException(0, "网络请求失败：" + ex.Message);
                }
                using (raw)
                {
                    GitHubHttpResponse response = ReadResponse(raw, maxBytes);
                    if (response.StatusCode == 304) return response;
                    return response;
                }
            }
        }

        private static GitHubHttpResponse ReadResponse(HttpWebResponse raw, int maxBytes)
        {
            GitHubHttpResponse response = new GitHubHttpResponse();
            response.StatusCode = (int)raw.StatusCode;
            response.ETag = raw.Headers["ETag"] ?? "";
            response.RetryAfter = raw.Headers["Retry-After"] ?? "";
            long remaining;
            if (long.TryParse(raw.Headers["X-RateLimit-Remaining"] ?? "", out remaining))
                response.RateLimitRemaining = remaining;
            long reset;
            if (long.TryParse(raw.Headers["X-RateLimit-Reset"] ?? "", out reset))
                response.RateLimitResetUnix = reset;
            if (response.StatusCode == 304) return response;
            using (Stream stream = raw.GetResponseStream())
            {
                if (stream == null) return response;
                using (MemoryStream memory = new MemoryStream())
                {
                    byte[] buffer = new byte[32768];
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (memory.Length + read > maxBytes)
                            throw new GitHubHttpException(response.StatusCode, "GitHub 响应超过大小上限。");
                        memory.Write(buffer, 0, read);
                    }
                    response.Bytes = memory.ToArray();
                }
            }
            return response;
        }
    }
}
