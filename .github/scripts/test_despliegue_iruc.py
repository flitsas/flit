"""Épica #14780: despliegue, puertos y cliente de servicio de IRUC en DEV, QA y PDN."""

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
DOCKERFILE_API = RAIZ / "services" / "core-iruc" / "Dockerfile"

API = ("4037", "5037", "6037")
WEB = ("4035", "5035", "6035")
GRPC = "8090"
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


class PerfilIruc(unittest.TestCase):
    def test_perfil_y_secretos_por_variable(self):
        api = _servicio("core-iruc")
        web = _servicio("frontend-iruc")
        self.assertEqual(api["profiles"], ["iruc"])
        self.assertEqual(web["profiles"], ["iruc"])
        self.assertIn("${CORE_IRUC_PORT:-4037}", api["environment"]["ASPNETCORE_URLS"])
        self.assertEqual(api["environment"]["Servicio__GrpcPort"], "${CORE_IRUC_GRPC_PORT:-8090}")
        for clave in (
            "ConnectionStrings__Servicio",
            "Platform__ServiceClient__ClientSecret",
            "Platform__Messaging__ConnectionString",
            "Iruc__Credenciales__Llaves__1",
        ):
            self.assertRegex(str(api["environment"][clave]), INTERPOLACION_VACIA, clave)
        self.assertRegex(str(web["environment"]["FLIT_SESSION_SECRET"]), INTERPOLACION_VACIA)
        self.assertEqual(web["environment"]["PORT"], "${IRUC_PORT:-4035}")
        identidad = _servicio("core-api")["environment"]
        self.assertRegex(str(identidad["Suite__Oidc__ServiceClients__svc-iruc__Secret"]), INTERPOLACION_VACIA)
        self.assertRegex(str(identidad["Suite__Oidc__ServiceClients__svc-api-externa__Secret"]), INTERPOLACION_VACIA)

    def test_gateway_apunta_al_puerto_del_ambiente(self):
        gateway = _servicio("gateway")["environment"]
        self.assertEqual(
            gateway["ReverseProxy__Clusters__core-iruc-cluster__Destinations__core-iruc-1__Address"],
            "http://core-iruc:${CORE_IRUC_PORT:-4037}/",
        )


class CdIruc(unittest.TestCase):
    def test_imagenes_y_puertos_por_ambiente(self):
        cd = yaml.safe_load(_texto(CD))
        self.assertEqual(cd["env"]["CORE_IRUC_IMAGE"], "ghcr.io/flitsas/flitdev/core-iruc")
        self.assertEqual(cd["env"]["FRONTEND_IRUC_IMAGE"], "ghcr.io/flitsas/flitdev/frontend-iruc")
        script = cd["jobs"]["setup"]["steps"][0]["run"]
        for web, api in zip(WEB, API, strict=True):
            self.assertIn(f"iruc_port={web}; core_iruc_port={api}", script)
        self.assertIn("iruc_port", cd["jobs"]["setup"]["outputs"])
        self.assertIn("core_iruc_port", cd["jobs"]["setup"]["outputs"])
        self.assertEqual(cd["jobs"]["build-core-iruc"]["needs"], "setup")
        self.assertEqual(cd["jobs"]["build-frontend-iruc"]["needs"], "setup")
        deploy = cd["jobs"]["deploy-gitops"]
        self.assertIn("build-core-iruc", deploy["needs"])
        self.assertIn("build-frontend-iruc", deploy["needs"])
        script_gitops = next(p["run"] for p in deploy["steps"] if p.get("name") == "Actualizar digests en flit-gitops")
        self.assertIn("core-iruc|frontend-iruc", script_gitops)
        self.assertIn("services/core-api/src/Flit.Modules.Security.Domain", _texto(DOCKERFILE_API))
        self.assertIn("Flit.Identidad.Grpc.Contracts", _texto(DOCKERFILE_API))
        self.assertIn("Flit.Consultas.Grpc.Contracts", _texto(DOCKERFILE_API))

    def test_puertos_documentados_y_unicos(self):
        texto = _texto(PUERTOS)
        for puerto in (*WEB, *API, GRPC):
            self.assertIn(f"`{puerto}`", texto)
        duenos: dict[str, set[str]] = {}
        for variable, numero in re.findall(r"\$\{([A-Z0-9_]+_PORT):-(\d+)\}", _texto(COMPOSE)):
            duenos.setdefault(numero, set()).add(variable)
        repetidos = {n: v for n, v in duenos.items() if len(v) > 1}
        self.assertEqual(repetidos, {})
        self.assertEqual(duenos.get("4037"), {"CORE_IRUC_PORT"})
        self.assertEqual(duenos.get("4035"), {"IRUC_PORT"})
        self.assertEqual(duenos.get(GRPC), {"CORE_IRUC_GRPC_PORT"})

    def test_clientes_y_ejemplo_sin_secretos(self):
        clientes = json.loads(_texto(APPSETTINGS_API))["Suite"]["Oidc"]["ServiceClients"]
        self.assertEqual(clientes["svc-iruc"]["Secret"], "")
        self.assertEqual(clientes["svc-api-externa"]["Secret"], "")
        ejemplo = _texto(ENV_EJEMPLO)
        for nombre in (
            "SVC_IRUC_CLIENT_SECRET",
            "SVC_API_EXTERNA_CLIENT_SECRET",
            "IRUC_SESSION_SECRET",
            "IRUC_CREDENCIALES_LLAVE_1",
            "CONNECTION_STRING_IRUC",
            "RABBITMQ_URL_IRUC",
        ):
            self.assertIn(nombre, ejemplo)
        for linea in ejemplo.splitlines():
            if re.match(r"#?\s*(SVC_IRUC_CLIENT_SECRET|SVC_API_EXTERNA_CLIENT_SECRET|IRUC_SESSION_SECRET|IRUC_CREDENCIALES_LLAVE_1|CONNECTION_STRING_IRUC|RABBITMQ_URL_IRUC)=", linea):
                self.assertEqual(linea.split("=", 1)[1].split("#")[0].strip(), "")


if __name__ == "__main__":
    unittest.main()
