--
-- PostgreSQL database dump
--



SET statement_timeout = 0;
SET lock_timeout = 0;
SET idle_in_transaction_session_timeout = 0;
SET transaction_timeout = 0;
SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;
SELECT pg_catalog.set_config('search_path', '', false);
SET check_function_bodies = false;
SET xmloption = content;
SET client_min_messages = warning;
SET row_security = off;

--
-- Name: public; Type: SCHEMA; Schema: -; Owner: -
--

-- *not* creating schema, since initdb creates it


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: __EFMigrationsHistory; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public."__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL
);


--
-- Name: accounts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.accounts (
    "Id" uuid NOT NULL,
    "FullName" character varying(100) NOT NULL,
    "Login" character varying(32) NOT NULL,
    "Phone" character varying(40) NOT NULL,
    "PasswordHash" character varying(200) NOT NULL,
    "Role" character varying(20) NOT NULL,
    "Status" character varying(20) NOT NULL,
    "TwoFactorEnabled" boolean NOT NULL,
    "CustomerId" uuid,
    "CreatedAt" timestamp with time zone NOT NULL,
    "Version" integer NOT NULL,
    CONSTRAINT ck_accounts_customer_profile CHECK (((("Role")::text = 'Admin'::text) OR (("Status")::text = 'PendingPhone'::text) OR ("CustomerId" IS NOT NULL))),
    CONSTRAINT ck_accounts_login CHECK ((("Login")::text ~ '^[a-z0-9_]{3,32}$'::text)),
    CONSTRAINT ck_accounts_phone CHECK (((("Status")::text = 'Deleted'::text) OR (("Phone")::text ~ '^\+79[0-9]{9}$'::text))),
    CONSTRAINT ck_accounts_role CHECK ((("Role")::text = ANY ((ARRAY['Customer'::character varying, 'Admin'::character varying])::text[]))),
    CONSTRAINT ck_accounts_status CHECK ((("Status")::text = ANY ((ARRAY['PendingPhone'::character varying, 'Active'::character varying, 'Blocked'::character varying, 'Deleted'::character varying])::text[])))
);


--
-- Name: audit_log; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.audit_log (
    "Id" uuid NOT NULL,
    "At" timestamp with time zone NOT NULL,
    "Action" character varying(60) NOT NULL,
    "AccountId" uuid,
    "Details" character varying(500)
);


--
-- Name: customers; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.customers (
    "Id" uuid NOT NULL,
    "FullName" character varying(100) NOT NULL,
    "Phone" character varying(16) NOT NULL,
    "Balance" numeric(12,2) NOT NULL,
    "Debt" numeric(12,2) NOT NULL,
    "Version" integer NOT NULL,
    CONSTRAINT ck_customers_balance CHECK (("Balance" >= (0)::numeric)),
    CONSTRAINT ck_customers_debt CHECK (("Debt" >= (0)::numeric))
);


--
-- Name: rentals; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.rentals (
    "Id" uuid NOT NULL,
    "CustomerId" uuid NOT NULL,
    "VehicleId" uuid NOT NULL,
    "TariffCode" character varying(40) NOT NULL,
    "StartedAt" timestamp with time zone NOT NULL,
    "FinishedAt" timestamp with time zone,
    "ReturnStationId" uuid,
    "DistanceKm" double precision,
    "Cost" numeric(12,2),
    "Version" integer NOT NULL,
    CONSTRAINT ck_rentals_cost CHECK ((("Cost" IS NULL) OR ("Cost" >= (0)::numeric))),
    CONSTRAINT ck_rentals_distance CHECK ((("DistanceKm" IS NULL) OR (("DistanceKm" >= (0)::double precision) AND ("DistanceKm" <= (200)::double precision)))),
    CONSTRAINT ck_rentals_finished_consistent CHECK (((("FinishedAt" IS NULL) = ("Cost" IS NULL)) AND (("FinishedAt" IS NULL) = ("DistanceKm" IS NULL)) AND (("FinishedAt" IS NULL) = ("ReturnStationId" IS NULL)))),
    CONSTRAINT ck_rentals_period CHECK ((("FinishedAt" IS NULL) OR ("FinishedAt" >= "StartedAt")))
);


--
-- Name: sessions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sessions (
    "Id" uuid NOT NULL,
    "AccountId" uuid NOT NULL,
    "TokenHash" character varying(64) NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "ExpiresAt" timestamp with time zone NOT NULL,
    "RevokedAt" timestamp with time zone,
    CONSTRAINT ck_sessions_expiry CHECK (("ExpiresAt" > "CreatedAt"))
);


--
-- Name: stations; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.stations (
    "Id" uuid NOT NULL,
    "Name" character varying(80) NOT NULL,
    "Capacity" integer NOT NULL,
    "Occupied" integer NOT NULL,
    "Version" integer NOT NULL,
    CONSTRAINT ck_stations_capacity CHECK ((("Capacity" >= 1) AND ("Capacity" <= 200))),
    CONSTRAINT ck_stations_occupied CHECK ((("Occupied" >= 0) AND ("Occupied" <= "Capacity")))
);


--
-- Name: vehicles; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.vehicles (
    "Id" uuid NOT NULL,
    "Code" character varying(20) NOT NULL,
    "Model" character varying(60) NOT NULL,
    "Status" character varying(20) NOT NULL,
    "StationId" uuid,
    vehicle_type character varying(8) NOT NULL,
    "Gears" integer,
    "ChargePercent" integer,
    "Version" integer NOT NULL,
    CONSTRAINT ck_vehicles_charge CHECK ((("ChargePercent" IS NULL) OR (("ChargePercent" >= 0) AND ("ChargePercent" <= 100)))),
    CONSTRAINT ck_vehicles_gears CHECK ((("Gears" IS NULL) OR (("Gears" >= 1) AND ("Gears" <= 30)))),
    CONSTRAINT ck_vehicles_rented_has_no_station CHECK (((("Status")::text = 'Rented'::text) = ("StationId" IS NULL))),
    CONSTRAINT ck_vehicles_status CHECK ((("Status")::text = ANY ((ARRAY['Available'::character varying, 'Rented'::character varying, 'Maintenance'::character varying])::text[]))),
    CONSTRAINT ck_vehicles_type CHECK (((vehicle_type)::text = ANY ((ARRAY['bicycle'::character varying, 'scooter'::character varying])::text[])))
);


--
-- Name: __EFMigrationsHistory PK___EFMigrationsHistory; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public."__EFMigrationsHistory"
    ADD CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId");


--
-- Name: accounts PK_accounts; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.accounts
    ADD CONSTRAINT "PK_accounts" PRIMARY KEY ("Id");


--
-- Name: audit_log PK_audit_log; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.audit_log
    ADD CONSTRAINT "PK_audit_log" PRIMARY KEY ("Id");


--
-- Name: customers PK_customers; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.customers
    ADD CONSTRAINT "PK_customers" PRIMARY KEY ("Id");


--
-- Name: rentals PK_rentals; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.rentals
    ADD CONSTRAINT "PK_rentals" PRIMARY KEY ("Id");


--
-- Name: sessions PK_sessions; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sessions
    ADD CONSTRAINT "PK_sessions" PRIMARY KEY ("Id");


--
-- Name: stations PK_stations; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.stations
    ADD CONSTRAINT "PK_stations" PRIMARY KEY ("Id");


--
-- Name: vehicles PK_vehicles; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.vehicles
    ADD CONSTRAINT "PK_vehicles" PRIMARY KEY ("Id");


--
-- Name: IX_accounts_CustomerId; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX "IX_accounts_CustomerId" ON public.accounts USING btree ("CustomerId") WHERE ("CustomerId" IS NOT NULL);


--
-- Name: IX_accounts_Login; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX "IX_accounts_Login" ON public.accounts USING btree ("Login");


--
-- Name: IX_accounts_Phone; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX "IX_accounts_Phone" ON public.accounts USING btree ("Phone");


--
-- Name: IX_audit_log_At; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX "IX_audit_log_At" ON public.audit_log USING btree ("At");


--
-- Name: IX_rentals_ReturnStationId; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX "IX_rentals_ReturnStationId" ON public.rentals USING btree ("ReturnStationId");


--
-- Name: IX_rentals_StartedAt; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX "IX_rentals_StartedAt" ON public.rentals USING btree ("StartedAt");


--
-- Name: IX_sessions_AccountId; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX "IX_sessions_AccountId" ON public.sessions USING btree ("AccountId");


--
-- Name: IX_sessions_TokenHash; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX "IX_sessions_TokenHash" ON public.sessions USING btree ("TokenHash");


--
-- Name: IX_stations_Name; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX "IX_stations_Name" ON public.stations USING btree ("Name");


--
-- Name: IX_vehicles_Code; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX "IX_vehicles_Code" ON public.vehicles USING btree ("Code");


--
-- Name: IX_vehicles_StationId; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX "IX_vehicles_StationId" ON public.vehicles USING btree ("StationId");


--
-- Name: ux_rentals_active_customer; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_rentals_active_customer ON public.rentals USING btree ("CustomerId") WHERE ("FinishedAt" IS NULL);


--
-- Name: ux_rentals_active_vehicle; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_rentals_active_vehicle ON public.rentals USING btree ("VehicleId") WHERE ("FinishedAt" IS NULL);


--
-- Name: ux_stations_name_ci; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_stations_name_ci ON public.stations USING btree (upper(("Name")::text));


--
-- Name: accounts FK_accounts_customers_CustomerId; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.accounts
    ADD CONSTRAINT "FK_accounts_customers_CustomerId" FOREIGN KEY ("CustomerId") REFERENCES public.customers("Id") ON DELETE RESTRICT;


--
-- Name: rentals FK_rentals_customers_CustomerId; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.rentals
    ADD CONSTRAINT "FK_rentals_customers_CustomerId" FOREIGN KEY ("CustomerId") REFERENCES public.customers("Id") ON DELETE RESTRICT;


--
-- Name: rentals FK_rentals_stations_ReturnStationId; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.rentals
    ADD CONSTRAINT "FK_rentals_stations_ReturnStationId" FOREIGN KEY ("ReturnStationId") REFERENCES public.stations("Id") ON DELETE RESTRICT;


--
-- Name: rentals FK_rentals_vehicles_VehicleId; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.rentals
    ADD CONSTRAINT "FK_rentals_vehicles_VehicleId" FOREIGN KEY ("VehicleId") REFERENCES public.vehicles("Id") ON DELETE RESTRICT;


--
-- Name: sessions FK_sessions_accounts_AccountId; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sessions
    ADD CONSTRAINT "FK_sessions_accounts_AccountId" FOREIGN KEY ("AccountId") REFERENCES public.accounts("Id") ON DELETE CASCADE;


--
-- Name: vehicles FK_vehicles_stations_StationId; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.vehicles
    ADD CONSTRAINT "FK_vehicles_stations_StationId" FOREIGN KEY ("StationId") REFERENCES public.stations("Id") ON DELETE RESTRICT;


--
-- PostgreSQL database dump complete
--


