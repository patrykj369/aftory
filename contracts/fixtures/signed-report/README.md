# Signed offline report fixture (PSCP-062)

`report.json` was written by the real tool from the lab measurement `lab/fixtures/measure/1-running.json` (kind changed to
`offline-runtime`, event id prefix `offline-`):

```
aftory-measure keygen --out-private site.key --out-public public.pem
aftory-measure sign --in event.json --key site.key --key-id 3f0b1a52-9c1e-4d7e-8a4b-6d2f0c9e5a17 --out report.json
```

Only the public key is kept. The private key was a throwaway in a temporary directory and was deleted; nothing here can
sign a new report. `contracts/test/contracts.test.mjs` verifies the signature with Node's own crypto, independently of
the .NET code that made and checks it (docs/60).
