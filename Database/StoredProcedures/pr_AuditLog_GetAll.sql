USE [SMS]
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

CREATE OR ALTER PROCEDURE [dbo].[pr_AuditLog_GetAll]
	@pUserID VARCHAR(50) = 'SYSTEM'
AS
BEGIN
	SET NOCOUNT ON;

	DECLARE @ErrorMessage NVARCHAR(4000), @ErrorSeverity INT, @ErrorState INT, @AuditMessage VARCHAR(4000);
	DECLARE @FunctionName VARCHAR(50) = 'pr_AuditLog_GetAll';

	BEGIN TRY
		SELECT
			[fldv_UserID],
			[fldv_Workstation],
			[fldd_EventDateTime],
			[fldv_MessageType],
			[fldv_Severity],
			[fldv_Module],
			[fldv_Function],
			[fldv_Description]
		FROM [dbo].[tbls_AuditLog]
		ORDER BY [fldd_EventDateTime] DESC;
	END TRY
	BEGIN CATCH
		SELECT @ErrorMessage = ERROR_MESSAGE(),
			   @ErrorSeverity = ERROR_SEVERITY(),
			   @ErrorState = ERROR_STATE();

		SET @AuditMessage = 'Error retrieving system audit log: ' + @ErrorMessage;
		EXEC [dbo].[sp_AddAuditLogEntry]
			@pUserID = @pUserID,
			@pMessageType = 'SMS_CRUD',
			@pSeverity = 'Error',
			@pModule = 'SMS_SystemAudit',
			@pFunction = @FunctionName,
			@pDescription = @AuditMessage;

		RAISERROR(@ErrorMessage, @ErrorSeverity, @ErrorState);
	END CATCH
END;
GO
