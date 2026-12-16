using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDMA.Remote.Connection
{
    internal sealed class AuditCorrelationRedirectHandler : DelegatingHandler
    {
        private const int MaxRedirects = 50;

        internal AuditCorrelationRedirectHandler(HttpMessageHandler innerHandler) : base(innerHandler)
        {
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var method = request.Method;
            var content = request.Content;
            bool keepCorrelation = request.Headers.Contains(AuditCorrelation.HeaderName);
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

            for (int redirects = 0; redirects < MaxRedirects; redirects++)
            {
                var destination = GetRedirectDestination(uri, response);
                if (destination == null)
                {
                    break;
                }

                keepCorrelation = keepCorrelation && Uri.Compare(uri, destination, UriComponents.SchemeAndServer,
                    UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) == 0;
                var status = (int)response.StatusCode;
                response.Dispose();

                // Match HttpClient's redirect handling for the read-only search POST.
                if (method == HttpMethod.Post && status >= 300 && status <= 303)
                {
                    method = HttpMethod.Get;
                    content = null;
                }

                using var redirected = new HttpRequestMessage(method, destination) { Version = request.Version, Content = content };
                foreach (var header in request.Headers)
                {
                    if (header.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
                        || (!keepCorrelation && header.Key.Equals(AuditCorrelation.HeaderName, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                    redirected.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }

                try
                {
                    response = await base.SendAsync(redirected, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    // The original request owns the search body.
                    redirected.Content = null;
                }
                uri = destination;
            }

            return response;
        }

        private static Uri? GetRedirectDestination(Uri uri, HttpResponseMessage response)
        {
            var status = (int)response.StatusCode;
            var location = response.Headers.Location;
            if (location == null || (status != 300 && status != 301 && status != 302 && status != 303 && status != 307 && status != 308))
            {
                return null;
            }

            var destination = location.IsAbsoluteUri ? location : new Uri(uri, location);
            if ((destination.Scheme != Uri.UriSchemeHttps && destination.Scheme != Uri.UriSchemeHttp)
                || (uri.Scheme == Uri.UriSchemeHttps && destination.Scheme != Uri.UriSchemeHttps))
            {
                return null;
            }
            return destination;
        }
    }
}
