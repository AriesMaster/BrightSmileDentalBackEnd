# Database relationships

```mermaid
erDiagram
    Services ||--o{ Appointments : "references"
    Users ||--o{ Appointments : "references"
    Users ||--o{ Appointments : "references"
    Users ||--o| Profiles : "references"
```

Diagram simplifies optional foreign keys; exact constraints are in schema.sql.
