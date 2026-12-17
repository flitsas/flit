"""ADR-0102: despliegue, puertos y cliente de servicio de Flotas en DEV, QA y PDN."""

from __future__ import annotations

import json
import re
import unittest
from pathlib import Path

import yaml

RAIZ = Path(__file__).resolve().parents[2]
COMPOSE = RAIZ / "docker-compose.prod.yml"
CD = RAIZ / ".github" / "workflows" / "cd.yml"
PUERTOS = RAIZ / "docs" / "despliegue-y-puertos.md"
ENV_EJEMPLO = RAIZ / ".env.prod.example"
APPSETTINGS_API = RAIZ / "services" / "core-api" / "src" / "Flit.Api" / "appsettings.json"
DOCKERFILE_API = RAIZ / "services" / "core-flotas" / "Dockerfile"

API = ("4038", "5038", "6038")
WEB = ("4036", "5036", "6036")
GRPC = "8091"
INTERPOLACION_VACIA = re.compile(r"^\$\{[A-Z0-9_]+(:-|:\?[^}]*)\}$")


def _texto(ruta: Path) -> str:
    return ruta.read_text(encoding="utf-8")


def _compose() -> dict:
    return yaml.safe_load(_texto(COMPOSE))


def _servicio(nombre: str) -> dict:
    servicios = _compose()["services"]
    if nombre not in servicios:
        raise AssertionError(f"docker-compose.prod.yml no tiene el servicio {nombre}")
    return servicios[nombre]


class PerfilFlotas(unittest.TestCase):
    def test_perfil_y_secretos_por_variable(self):
        api = _servicio("core-flotas")
        web = _servicio("frontend-flotas")
        self.assertEqual(api["profiles"], ["flotas"])
        self.assertEqual(web["profiles"], ["flotas"])
        self.assertIn("${CORE_FLOTAS_PORT:-4038}", api["environment"]["ASPNETCORE_URLS"])
        self.assertEqual(api["environment"]["Servicio__GrpcPort"], "${CORE_FLOTAS_GRPC_PORT:-8091}")
        for clave in (
            "ConnectionStrings__Servicio",
            "Platform__ServiceClient__ClientSecret",
            "Platform__Messaging__ConnectionString",
        ):
            self.assertRegex(str(api["environment"][clave]), INTERPOLACION_VACIA, clave)
        self.assertRegex(str(web["environment"]["FLIT_SESSION_SECRET"]), INTERPOLACION_VACIA)
        self.assertEqual(web["environment"]["PORT"], "${FLOTAS_PORT:-4036}")
        identidad = _servicio("core-api")["environment"]
        self.assertRegex(str(identidad["Suite__Oidc__ServiceClients__svc-flotas__Secret"]), INTERPOLACION_VACIA)

    def test_gateway_apunta_al_puerto_del_ambiente(self):
        gateway = _servicio("gateway")["environment"]
        self.assertEqual(
            gateway["ReverseProxy__Clusters__core-flotas-cluster__Destinations__core-flotas-1__Address"],
            "http://core-flotas:${CORE_FLOTAS_PORT:-4038}/",
        )


class CdFlotas(unittest.TestCase):
    def test_imagenes_y_puertos_por_ambiente(self):
        cd = yaml.safe_load(_texto(CD))
        self.assertEqual(cd["env"]["CORE_FLOTAS_IMAGE"], "ghcr.io/flitsas/flitdev/core-flotas")
        self.assertEqual(cd["env"]["FRONTEND_FLOTAS_IMAGE"], "ghcr.io/flitsas/flitdev/frontend-flotas")
        script = cd["jobs"]["setup"]["steps"][0]["run"]
        for web, api in zip(WEB, API, strict=True):
            self.assertIn(f"flotas_port={web}; core_flotas_port={api}", script)
        self.assertIn("flotas_port", cd["jobs"]["setup"]["outputs"])
        self.assertIn("core_flotas_port", cd["jobs"]["setup"]["outputs"])
        self.assertEqual(cd["jobs"]["build-core-flotas"]["needs"], "setup")
        self.assertEqual(cd["jobs"]["build-frontend-flotas"]["needs"], "setup")
        deploy = cd["jobs"]["deploy-gitops"]
        self.assertIn("build-core-flotas", deploy["needs"])
        self.assertIn("build-frontend-flotas", deploy["needs"])
        script_gitops = next(p["run"] for p in deploy["steps"] if p.get("name") == "Actualizar digests en flit-gitops")
        self.assertIn("core-flotas|frontend-flotas", script_gitops)
        self.assertIn("Flit.Platform.Sdk", _texto(DOCKERFILE_API))
        self.assertIn("Flit.Platform.Grpc.Contracts", _texto(DOCKERFILE_API))
        self.assertIn("Flit.Identidad.Grpc.Contracts", _texto(DOCKERFILE_API))

    def test_puertos_documentados_y_unicos(self):
        texto = _texto(PUERTOS)
        for puerto in (*WEB, *API, GRPC):
            self.assertIn(f"`{puerto}`", texto)
        duenos: dict[str, set[str]] = {}
        for variable, numero in re.findall(r"\$\{([A-Z0-9_]+_PORT):-(\d+)\}", _texto(COMPOSE)):
            duenos.setdefault(numero, set()).add(variable)
        repetidos = {n: v for n, v in duenos.items() if len(v) > 1}
        self.assertEqual(repetidos, {})
        self.assertEqual(duenos.get("4038"), {"CORE_FLOTAS_PORT"})
        self.assertEqual(duenos.get("4036"), {"FLOTAS_PORT"})
        self.assertEqual(duenos.get(GRPC), {"CORE_FLOTAS_GRPC_PORT"})

    def test_clientes_y_ejemplo_sin_secretos(self):
        clientes = json.loads(re.sub(r"^\s*//.*$", "", _texto(APPSETTINGS_API), flags=re.M))["Suite"]["Oidc"]["ServiceClients"]
        self.assertEqual(clientes["svc-flotas"]["Secret"], "")
        ejemplo = _texto(ENV_EJEMPLO)
        nombres = ("SVC_FLOTAS_CLIENT_SECRET", "FLOTAS_SESSION_SECRET", "CONNECTION_STRING_FLOTAS", "RABBITMQ_URL_FLOTAS")
        for nombre in nombres:
            self.assertIn(nombre, ejemplo)
        for linea in ejemplo.splitlines():
            if re.match(rf"#?\s*({'|'.join(nombres)})=", linea):
                self.assertEqual(linea.split("=", 1)[1].split("#")[0].strip(), "")


if __name__ == "__main__":
    unittest.main()
