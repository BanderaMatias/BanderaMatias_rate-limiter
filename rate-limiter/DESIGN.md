# Rate Limiter — Diseño

Implementación del capítulo 4 de *System Design Interview* (Vol. 1). Limita a cada cliente a N
requests por ventana de tiempo y responde al excedente con `429 Too Many Requests`.

## Arquitectura

```
Request → RateLimitingMiddleware → KeyedRateLimiter → TokenBucketState
          identifica al cliente,   un balde por       recarga y consumo
          headers y 429            cliente, lock      de fichas
```

El cliente se identifica por el header `X-Api-Key` o, si no lo envía, por su IP.

## Decisiones

Token bucket: Cada cliente tiene un balde con `limit` fichas, cada request gasta una y se repone
una cada `window / limit`.

Los Tokens se guardan en ticks (100 ns) y se recalculan al llegar cada request:
no hace falta un timer ni hay errores de punto flotante. El reloj es monotónico, así que no lo
afectan los cambios de hora.

Cada verificación es una búsqueda en un diccionario y unas pocas cuentas, sin I/O. Lo dividiría solo si un profiler mostrara contención.

Una vez por ventana se borran los baldes llenos. Un balde lleno equivale a uno nuevo, así que borrarlo nunca cambia una decisión.

Una configuración inválida impide que la app arranque.

## Trade-offs

Decisión --> Beneficio --> Costo 

Token bucket --> Acepta ráfagas legítimas --> Un cliente puede hacer hasta casi 2× `limit` en una ventana: el límite se cumple en promedio

Estado en memoria --> Sin red ni infraestructura --> Cada servidor aplica su propio límite, y se pierde al reiniciar

Un solo lock --> Simple y correcto --> Todos los clientes compiten por él

Límite único --> Poca configuración --> Sin límites por endpoint ni por tipo de cliente

## Tests

`dotnet test` corre 29 tests, sin esperas reales porque el reloj es falso (`FakeTimeProvider`). Cubren
el algoritmo, la concurrencia, la limpieza de clientes, la exactitud de `RetryAfter` y el pipeline
HTTP completo.

## Cómo usé IA

Hice este proyecto con Claude Code, que escribió el código, los tests y la
documentación de este repositorio bajo mi dirección.

- Le di la consigna del desafío y elegí C#. Claude propuso el rate limiter como
  problema, el alcance y la división en dos proyectos. 
- Creo el núcleo, el middleware, los tests, el Dockerfile. También
  corrió los tests y probó el servidor.
- Le pedí que me explicara el sistema paso a paso y que revisara la estructura de
  archivos según Clean Code. A partir de esa revisión le hice mover cada tipo a su propio archivo.
  Después le hice quitar el segundo algoritmo, junto con la interfaz, el enum y la opción de
  configuración que solo existían para poder elegir entre los dos.
