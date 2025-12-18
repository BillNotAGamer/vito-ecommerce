# Vito E-Shop

Full-stack demo for an elegant womenswear storefront (Next.js 16 + Tailwind) backed by an ASP.NET 8 Web API + SQL Server + MongoDB.

## Getting started

1. Restore and migrate the SQL database, then trigger the development seed:

   ```powershell
   pwsh scripts/setup-dev.ps1
   ```

   The script runs `dotnet ef database update` using `backend/VitoEShop.API` and POSTs to `https://localhost:7153/api/dev/seed` (override with `-ApiBaseUrl` if you host on another port). Use `-SkipSeed` to skip the HTTP call.

2. Start the backend:

   ```powershell
   dotnet run --project backend/VitoEShop.API
   ```

3. Start the frontend:

   ```powershell
   cd frontend
   npm install
   npm run dev
   ```

4. Sign in with the seeded admin account `admin@vito.local / P@ssw0rd!` to access the `/admin` console.

