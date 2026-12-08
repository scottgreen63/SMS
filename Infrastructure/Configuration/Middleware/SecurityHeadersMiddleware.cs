//-----------------------------------------------------------------------
// <copyright file="SecurityHeadersMiddleware.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: ASP.NET Core middleware providing security headers for protection against common web vulnerabilities.
//                  ASP.NET Core middleware component providing cross-cutting
//                  security concerns in the HTTP request pipeline.
// </copyright>
//-----------------------------------------------------------------------


//-----------------------------------------------------------------------
// <copyright file="SecurityHeadersMiddleware.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: ASP.NET Core middleware providing security headers for protection against common web vulnerabilities.
//                  ASP.NET Core middleware component providing cross-cutting
//                  security concerns in the HTTP request pipeline.
// </copyright>
//-----------------------------------------------------------------------

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace SMS_Infrastructure.Configuration.Middleware
{
    /// <summary>
    /// Middleware that adds security headers to HTTP responses to protect against common web vulnerabilities
    /// including clickjacking, MIME sniffing, XSS attacks, and unauthorized content injection
    /// </summary>
    public class SecurityHeadersMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<SecurityHeadersMiddleware> _logger;
        private readonly SecurityHeadersOptions _options;

        public SecurityHeadersMiddleware(
            RequestDelegate next,
            ILogger<SecurityHeadersMiddleware> logger,
            IOptions<SecurityHeadersOptions> options)
        {
            _next = next;
            _logger = logger;
            _options = options.Value ?? new SecurityHeadersOptions();
        }

        public async Task InvokeAsync(HttpContext context)
        {
            // Add security headers before calling the next middleware
            AddSecurityHeaders(context);

            // Continue to the next middleware in the pipeline
            await _next(context);
        }

        private void AddSecurityHeaders(HttpContext context)
        {
            if (!_options.Enabled)
            {
                return;
            }

            var response = context.Response;
            var request = context.Request;

            try
            {
                // Only add headers if they haven't been set already
                if (!response.Headers.ContainsKey("X-Frame-Options"))
                {
                    response.Headers["X-Frame-Options"] = _options.FrameOptions;
                }

                if (!response.Headers.ContainsKey("X-Content-Type-Options"))
                {
                    response.Headers["X-Content-Type-Options"] = _options.ContentTypeOptions;
                }

                if (!response.Headers.ContainsKey("X-XSS-Protection"))
                {
                    response.Headers["X-XSS-Protection"] = _options.XssProtection;
                }

                if (!response.Headers.ContainsKey("Referrer-Policy"))
                {
                    response.Headers["Referrer-Policy"] = _options.ReferrerPolicy;
                }

                if (_options.ContentSecurityPolicy.Enabled)
                {
                    var cspHeaderName = _options.ContentSecurityPolicy.ReportOnly
                        ? "Content-Security-Policy-Report-Only"
                        : "Content-Security-Policy";

                    if (!response.Headers.ContainsKey(cspHeaderName))
                    {
                        var csp = BuildContentSecurityPolicy(request);
                        response.Headers[cspHeaderName] = csp;
                    }
                }

                if (!response.Headers.ContainsKey("Permissions-Policy"))
                {
                    response.Headers["Permissions-Policy"] = _options.PermissionsPolicy;
                }

                // Add Strict-Transport-Security for HTTPS requests
                if (_options.EnableHSTS && request.IsHttps && !response.Headers.ContainsKey("Strict-Transport-Security"))
                {
                    var hstsValue = _options.HSTSIncludeSubDomains
                        ? $"max-age={_options.HSTSMaxAge}; includeSubDomains"
                        : $"max-age={_options.HSTSMaxAge}";
                    response.Headers["Strict-Transport-Security"] = hstsValue;
                }

                // Cross-Origin policies for API endpoints
                if (_options.EnableApiCrossOriginPolicies && request.Path.StartsWithSegments("/api"))
                {
                    if (!response.Headers.ContainsKey("Cross-Origin-Embedder-Policy"))
                    {
                        response.Headers["Cross-Origin-Embedder-Policy"] = _options.CrossOriginEmbedderPolicy;
                    }

                    if (!response.Headers.ContainsKey("Cross-Origin-Opener-Policy"))
                    {
                        response.Headers["Cross-Origin-Opener-Policy"] = _options.CrossOriginOpenerPolicy;
                    }
                }

                if (_options.LogHeaderApplication)
                {
                    _logger.LogInfrastructureDebug("Security headers applied to {Method} {Path} from {RemoteIP}",
                        request.Method,
                        request.Path,
                        GetClientIpAddress(context));
                }
            }
            catch (Exception ex)
            {
                // Log error but don't break the pipeline
                _logger.LogInfrastructureWarning(ex, "Failed to add security headers for {Path}", request.Path);
            }
        }

        /// <summary>
        /// Build Content Security Policy optimized for Blazor Server applications
        /// </summary>
        private string BuildContentSecurityPolicy(HttpRequest request)
        {
            var cspBuilder = new List<string>();
            var isDevMode = IsDebugEnvironment(request);
            var allowDevSources = isDevMode && _options.ContentSecurityPolicy.AllowDevelopmentSources;

            // Default source policy - only allow same origin
            cspBuilder.Add("default-src 'self'");

            // Script sources - Blazor Server needs inline scripts and eval for SignalR
            var scriptSources = new List<string>
            {
                "'self'",
                "'unsafe-inline'",
                "'unsafe-eval'",
                "https://cdn.jsdelivr.net",
                "https://cdnjs.cloudflare.com",
                "https://unpkg.com"
            };

            if (allowDevSources)
            {
                scriptSources.Add("localhost:*");
                scriptSources.Add("127.0.0.1:*");
                scriptSources.Add("*.visualstudio.com");
            }

            scriptSources.AddRange(_options.ContentSecurityPolicy.AdditionalScriptSources);
            cspBuilder.Add($"script-src {BuildSourceList(scriptSources)}");

            // Style sources - Blazor and Radzen need inline styles, plus CDNs and Map services
            var styleSources = new List<string>
            {
                "'self'",
                "'unsafe-inline'",
                "data:",
                "https://cdn.jsdelivr.net",
                "https://cdnjs.cloudflare.com",
                "https://fonts.googleapis.com",
                "https://unpkg.com"
            };
            styleSources.AddRange(_options.ContentSecurityPolicy.AdditionalStyleSources);
            cspBuilder.Add($"style-src {BuildSourceList(styleSources)}");

            // Font sources - support web fonts and data URIs
            cspBuilder.Add("font-src 'self' data: https://cdnjs.cloudflare.com https://fonts.gstatic.com");

            // Image sources - support data URIs and blob for dynamic images + map tiles
            cspBuilder.Add("img-src 'self' data: blob: https://tile.openstreetmap.org https://*.tile.openstreetmap.org https://server.arcgisonline.com https://*.arcgisonline.com https://cdn.portofportland.com https://*.portofportland.com https://unpkg.com");

            // Connect sources - WebSocket connections for Blazor SignalR + Map services
            var connectSources = new List<string>
            {
                "'self'",
                "ws:",
                "wss:",
                "https://cdn.jsdelivr.net",
                "https://nominatim.openstreetmap.org",
                "https://server.arcgisonline.com",
                "https://tile.openstreetmap.org",
                "https://*.tile.openstreetmap.org",
                "https://unpkg.com"
            };

            if (allowDevSources)
            {
                connectSources.Add("http://localhost:*");
                connectSources.Add("https://localhost:*");
                connectSources.Add("*.visualstudio.com");
            }

            connectSources.AddRange(_options.ContentSecurityPolicy.AdditionalConnectSources);
            cspBuilder.Add($"connect-src {BuildSourceList(connectSources)}");

            // Media sources
            cspBuilder.Add("media-src 'self'");

            // Object restrictions - more secure to block these completely
            cspBuilder.Add("object-src 'none'");

            // Base URI restriction
            cspBuilder.Add("base-uri 'self'");

            // Form action restriction
            cspBuilder.Add("form-action 'self'");

            // Frame ancestors (allow same-origin instead of none for IIS compatibility)
            cspBuilder.Add("frame-ancestors 'self'");

            // Remove invalid embed-src directive (not a standard CSP directive)
            // Use object-src 'none' instead which is more secure

            if (!string.IsNullOrWhiteSpace(_options.ContentSecurityPolicy.ReportUri))
            {
                cspBuilder.Add($"report-uri {_options.ContentSecurityPolicy.ReportUri.Trim()}");
            }

            return string.Join("; ", cspBuilder);
        }

        private static string BuildSourceList(IEnumerable<string> values)
        {
            return string.Join(" ", values
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Check if we're in a debug/development environment
        /// </summary>
        private bool IsDebugEnvironment(HttpRequest request)
        {
            // Check for development indicators
            return request.Host.Host.Contains("localhost") || 
                   request.Host.Host.Contains("127.0.0.1") ||
                   request.Host.Host.EndsWith(".local") ||
                   request.Headers.ContainsKey("X-Development-Mode") ||
                   Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") == "Development";
        }

        /// <summary>
        /// Get client IP address from various possible headers
        /// </summary>
        private string GetClientIpAddress(HttpContext context)
        {
            try
            {
                // Check for forwarded headers first (load balancer/proxy scenarios)
                string? ipAddress = context.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',').FirstOrDefault()?.Trim()
                                ?? context.Request.Headers["X-Real-IP"].FirstOrDefault()
                                ?? context.Request.Headers["CF-Connecting-IP"].FirstOrDefault() // Cloudflare
                                ?? context.Connection.RemoteIpAddress?.MapToIPv4()?.ToString();

                return string.IsNullOrEmpty(ipAddress) ? "Unknown" : ipAddress;
            }
            catch
            {
                return "Unknown";
            }
        }
    }
}
