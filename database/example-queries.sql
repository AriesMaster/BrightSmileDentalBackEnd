SELECT s."Name",COUNT(a."Id") AS appointment_count FROM "Services" s LEFT JOIN "Appointments" a ON a."ServiceId"=s."Id" GROUP BY s."Id",s."Name";
SELECT AVG("Price") FROM "Services";
