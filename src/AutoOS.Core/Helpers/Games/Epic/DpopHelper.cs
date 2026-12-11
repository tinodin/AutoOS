using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AutoOS.Core.Helpers.Logging;

namespace AutoOS.Core.Helpers.Games.Epic;

internal static partial class DpopHelper
{
	private static readonly CngProvider Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider;

	private static readonly string[] ContainerNames =
	[
		"Epic/EpicGamesLauncher/EOS/Auth",
		@"Epic\EpicGamesLauncher\EOS\Auth"
	];

	private static readonly Lazy<IReadOnlyList<DpopKey>> Keys = new(OpenKeys);

	internal static IReadOnlyList<DpopKey> GetKeys()
	{
		return Keys.Value;
	}

	internal static string? GetBoundThumbprint(string token)
	{
		string[] parts = token.Split('.');

		if (parts.Length != 3)
		{
			return null;
		}

		try
		{
			string payload = Encoding.UTF8.GetString(Base64UrlDecode(parts[1]));

			return JsonNode.Parse(payload)?["cnf"]?["jkt"]?.GetValue<string>();
		}
		catch (Exception ex) when (ex is FormatException or JsonException)
		{
			return null;
		}
	}

	internal static string? CreateProof(DpopKey key, string method, string url, string? nonce = null)
	{
		long iat = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		string jti = Base64UrlEncode(RandomNumberGenerator.GetBytes(24));

		var header = new JsonObject
		{
			["typ"] = "dpop+jwt",
			["alg"] = "ES256",
			["jwk"] = JsonNode.Parse(key.Jwk)
		};

		var claims = new JsonObject
		{
			["htm"] = method.ToUpperInvariant(),
			["htu"] = url,
			["jti"] = jti,
			["iat"] = iat
		};

		if (!string.IsNullOrEmpty(nonce))
		{
			claims["nonce"] = nonce;
		}

		string signingInput = $"{Base64UrlEncode(Encoding.UTF8.GetBytes(header.ToJsonString()))}.{Base64UrlEncode(Encoding.UTF8.GetBytes(claims.ToJsonString()))}";

		try
		{
			byte[] signature = key.Ecdsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

			return $"{signingInput}.{Base64UrlEncode(signature)}";
		}
		catch (CryptographicException ex)
		{
			LogHelper.LogError(ex, $"Failed to sign the DPoP proof for container {key.ContainerName}");

			return null;
		}
	}

	internal static string ToBase64Url(byte[] data)
	{
		return Base64UrlEncode(data);
	}

	private static IReadOnlyList<DpopKey> OpenKeys()
	{
		var keys = new List<DpopKey>();

		foreach (string container in ContainerNames)
		{
			CngKey? cngKey = null;

			try
			{
				cngKey = CngKey.Open(container, Provider);

				if (cngKey.Algorithm != CngAlgorithm.ECDsaP256)
				{
					cngKey.Dispose();
					continue;
				}

				var ecdsa = new ECDsaCng(cngKey);
				ECParameters parameters = ecdsa.ExportParameters(includePrivateParameters: false);

				if (parameters.Curve.Oid.Value != "1.2.840.10045.3.1.7" || parameters.Q.X == null || parameters.Q.Y == null || parameters.Q.X.Length != 32 || parameters.Q.Y.Length != 32)
				{
					ecdsa.Dispose();
					cngKey.Dispose();
					continue;
				}

				string x = Base64UrlEncode(parameters.Q.X);
				string y = Base64UrlEncode(parameters.Q.Y);
				string jwk = $"{{\"kty\":\"EC\",\"crv\":\"P-256\",\"x\":\"{x}\",\"y\":\"{y}\"}}";
				string thumbprint = ComputeThumbprint(x, y);

				keys.Add(new DpopKey(container, cngKey, ecdsa, jwk, thumbprint));
				cngKey = null;
			}
			catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException or ArgumentException)
			{
			}
			finally
			{
				cngKey?.Dispose();
			}
		}

		return keys;
	}

	private static string ComputeThumbprint(string x, string y)
	{
		string canonical = $"{{\"crv\":\"P-256\",\"kty\":\"EC\",\"x\":\"{x}\",\"y\":\"{y}\"}}";

		return Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(canonical)));
	}

	private static string Base64UrlEncode(byte[] data)
	{
		return Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
	}

	private static byte[] Base64UrlDecode(string data)
	{
		string padded = data.Replace('-', '+').Replace('_', '/');

		return Convert.FromBase64String(padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '='));
	}

	internal sealed partial class DpopKey : IDisposable
	{
		private readonly CngKey _cngKey;

		internal DpopKey(string containerName, CngKey cngKey, ECDsaCng ecdsa, string jwk, string thumbprint)
		{
			ContainerName = containerName;
			_cngKey = cngKey;
			Ecdsa = ecdsa;
			Jwk = jwk;
			Thumbprint = thumbprint;
		}

		internal string ContainerName { get; }

		internal ECDsaCng Ecdsa { get; }

		internal string Jwk { get; }

		internal string Thumbprint { get; }

		public void Dispose()
		{
			Ecdsa.Dispose();
			_cngKey.Dispose();
		}
	}
}
