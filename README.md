# ConviTEC – Inventario distribuido y sistema de pedidos

Proyecto 2 de CE1103 Algoritmos y Estructuras de Datos I, TEC.
Integrantes: Andron Umaña, Kendall Vargas, Celeste Escobar y Abigail Saborio.
El frontend (`wwwroot`) se hizo con asistencia de IA.

## Configuración
- .NET 10 SDK y Docker.
- RabbitMQ, en una de las computadoras:
  ```
  docker run -d --name rabbitmq -p 5672:5672 -p 15672:15672 -e RABBITMQ_DEFAULT_USER=convitec -e RABBITMQ_DEFAULT_PASS=convitec rabbitmq:3-management
  ```
- Sedes, rutas, productos e inventario inicial: carpeta `config/`.

## Compilación
```
dotnet build
```

## Ejecución
Una terminal por sede (`LIB`, `ALA`, `SJO`, `LIM`), cada una con su propio puerto:
```
dotnet run --project src/ConviTEC --no-launch-profile -- --sede ALA --puerto 5002 --rabbit <IP de RabbitMQ>
```
Web de la sede: `http://localhost:<puerto>`
Pruebas: `dotnet run --project src/ConviTEC --no-launch-profile -- --pruebas`

## Diagrama UML de clases
Ver [docs/uml/DiagramasUML.pdf](docs/uml/DiagramasUML.pdf). El documento de diseño está en [docs/diseno/DocumentoDiseno.pdf](docs/diseno/DocumentoDiseno.pdf).