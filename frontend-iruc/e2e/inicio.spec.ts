import { expect, test } from "@playwright/test";

// Requiere la suite local levantada (hub, gateway, core-iruc). Sin sesión, IRUC lleva al login del hub.
test("sin sesión, el inicio redirige al login", async ({ page }) => {
  await page.goto("/");
  await expect(page).toHaveURL(/\/auth\/login|\/login/);
});
