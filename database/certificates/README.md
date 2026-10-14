# Supabase database trust anchor

`supabase-prod-ca-2021.crt` is a public CA certificate, not a private key or credential. Downloaded October 14, 2026 through the Staging-Budgee dashboard's Database Settings → Download certificate link:

[Dashboard-published certificate](https://supabase-downloads.s3-ap-southeast-1.amazonaws.com/prod/ssl/prod-ca-2021.crt)

Subject/issuer: Supabase Root 2021 CA. Valid April 28, 2021 through April 26, 2031. SHA-256 fingerprint:

`80:70:25:AD:50:D4:ED:21:9D:2C:9C:7D:29:9C:00:4F:82:4E:B0:0C:F7:F6:5A:FE:F6:07:D0:7B:72:E6:CA:FA`

Use it per connection with VerifyFull; do not install it globally or disable hostname validation. Docker packages it at `/app/certificates/supabase-prod-ca-2021.crt`. For local .NET/psql, use its absolute checkout path. Recheck the dashboard's published certificate/fingerprint when Supabase rotates its CA or before this certificate expires.
