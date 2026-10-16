using FluentAssertions;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Tests.Domain
{
    public class ProjectTests
    {
        private readonly string _projectName = "Test Project";
        private readonly string _projectDescription = "Test Description";
        private readonly string _ownerId = "User-123";

        [Fact]
        public void Ctor_ShouldCreateActiveProject_WithTimestamps_AndAtLeastOneMember()
        {
            var project = CreateValidProject();

            project.Id.Should().NotBeEmpty();
            project.IsActive.Should().BeTrue();
            project.NormalizedName.Should().Be("TEST PROJECT");

            var now = DateTime.UtcNow;
            project.CreatedAt.Should().BeCloseTo(now, TimeSpan.FromSeconds(2));
            project.UpdatedAt.Should().BeCloseTo(now, TimeSpan.FromSeconds(2));

            project.OwnerUserId.Should().Be(_ownerId);

            project.Members.Should().NotBeNull();
            project.Members.Should().NotBeEmpty();
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Ctor_ShouldThrow_WhenOwnerUserIdIsInvalid(string? ownerUserId)
        {
            var act = () => new Project(_projectName, _projectDescription, ownerUserId!);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage("*required*");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Ctor_ShouldThrow_WhenNameIsInvalid(string? name)
        {
            var act = () => new Project(name!, _projectDescription, _ownerId);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage("*required*");
        }

        [Fact]
        public void Ctor_ShouldThrow_WhenNameExceedsMaxLength()
        {
            var tooLong = new string('A', ProjectConstants.NameMaxLength + 1);
            var act = () => new Project(tooLong, _projectDescription, _ownerId);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage($"*at most {ProjectConstants.NameMaxLength}*");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Ctor_ShouldThrow_WhenDescriptionIsInvalid(string? description)
        {
            var act = () => new Project(_projectName, description!, _ownerId);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage("*required*");
        }

        [Fact]
        public void Ctor_ShouldThrow_WhenDescriptionExceedsMaxLength()
        {
            var tooLong = new string('A', ProjectConstants.DescriptionMaxLength + 1);

            var act = () => new Project(_projectName, tooLong, _ownerId);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage($"*at most {ProjectConstants.DescriptionMaxLength}*");
        }

        [Fact]
        public void Ctor_ShouldThrow_WhenEndDateProvidedWithoutStartDate()
        {
            var act = () => new Project(_projectName, _projectDescription, _ownerId, startDate: null, endDate: DateTime.UtcNow);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage("*cannot be empty*");
        }

        [Fact]
        public void Ctor_ShouldThrow_WhenStartDateIsNotUtc()
        {
            var start = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Local);
            var act = () => new Project(_projectName, _projectDescription, _ownerId, startDate: start);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage("*must be UTC*");
        }

        [Fact]
        public void Ctor_ShouldThrow_WhenEndDateIsNotUtc()
        {
            var start = DateTime.UtcNow;
            var end = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Local);

            var act = () => new Project(_projectName, _projectDescription, _ownerId, startDate: start, endDate: end);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage("*must be UTC*");
        }

        [Fact]
        public void Ctor_ShouldThrow_WhenEndDateEarlierThanStartDate()
        {
            var start = DateTime.UtcNow;
            var end = DateTime.UtcNow.AddDays(-1);

            var act = () => new Project(_projectName, _projectDescription, _ownerId, startDate: start, endDate: end);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage("*cannot be earlier*");
        }

        [Fact]
        public void Ctor_ShouldThrow_WhenEndDateEarlierThanStartDateOnSameDate()
        {
            var start = new DateTime(2026, 4, 18, 23, 0, 0, DateTimeKind.Utc);
            var end = new DateTime(2026, 4, 18, 1, 0, 0, DateTimeKind.Utc);

            var act = () => new Project(_projectName, _projectDescription, _ownerId, startDate: start, endDate: end);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage("*cannot be earlier*");
        }

        [Fact]
        public void UpdateInfo_ShouldUpdateFields_AndTouchUpdatedIt()
        {
            var project = CreateValidProject();
            var beforeUpdate = project.UpdatedAt;

            var newStart = DateTime.UtcNow;
            var newEnd = newStart.AddMonths(1);

            var newName = "Updated Name";
            var newDescription = "Updated Description";

            project.UpdateInfo(newName, newDescription, newStart, newEnd);

            project.Name.Should().Be(newName);
            project.NormalizedName.Should().Be("UPDATED NAME");
            project.Description.Should().Be(newDescription);
            project.StartDate.Should().Be(newStart);
            project.EndDate.Should().Be(newEnd);

            project.UpdatedAt.Should().BeOnOrAfter(beforeUpdate);
        }

        [Fact]
        public void UpdateInfo_ShouldThrow_WhenProjectInactive()
        {
            var project = CreateValidProject();
            project.Deactivate();

            var newName = "Updated Name";
            var newDescription = "Updated Description";

            var act = () => project.UpdateInfo(newName, newDescription, null, null);

            act.Should()
                .Throw<InvalidOperationException>()
                .WithMessage("*inactive*");
        }

        [Fact]
        public void SetDates_ShouldSetDates_AndTouchUpdatedAt()
        {
            var project = CreateValidProject();
            var beforeUpdate = project.UpdatedAt;

            var newStart = DateTime.UtcNow;
            var newEnd = newStart.AddMonths(1);

            project.SetDates(newStart, newEnd);

            project.StartDate.Should().Be(newStart);
            project.EndDate.Should().Be(newEnd);
            project.UpdatedAt.Should().BeOnOrAfter(beforeUpdate);
        }

        [Fact]
        public void Deactivate_ShouldSetInactive_DeactivatedAt_AndTouchUpdatedAt()
        {
            var project = CreateValidProject();
            var beforeUpdate = project.UpdatedAt;
            var now = DateTime.UtcNow;
            project.Deactivate();

            project.IsActive.Should().BeFalse();
            project.DeactivatedAt.Should().NotBeNull();
            project.DeactivatedAt!.Value.Should().BeCloseTo(now, TimeSpan.FromSeconds(2));
            project.UpdatedAt.Should().BeOnOrAfter(beforeUpdate);
        }

        [Fact]
        public void Deactivate_ShouldSetNonOwnerMembersInactive()
        {
            var project = CreateValidProject();
            project.AddMember("Member-1");
            project.AddMember("Member-2");

            project.Deactivate();

            project.Members.Where(m => m.UserId != _ownerId)
                .Should().OnlyContain(m => !m.IsActive && m.LeftAt.HasValue);

            project.Members.Single(m => m.UserId == _ownerId).IsActive.Should().BeTrue();
            project.Members.Single(m => m.UserId == _ownerId).LeftAt.Should().BeNull();
        }

        [Fact]
        public void Deactivate_Should_BeIdempotent()
        {
            var project = CreateValidProject();
            project.Deactivate();

            var deactivatedAt = project.DeactivatedAt;
            var updatedAt = project.UpdatedAt;

            project.Deactivate();

            project.IsActive.Should().BeFalse();
            project.DeactivatedAt.Should().Be(deactivatedAt);
            project.UpdatedAt.Should().Be(updatedAt);
        }

        [Fact]
        public void Activate_ShouldSetActive_ClearDeactivatedAt_AndTouchUpdatedAt()
        {
            var project = CreateValidProject();
            project.Deactivate();

            var beforeUpdate = project.UpdatedAt;

            project.Activate();

            project.IsActive.Should().BeTrue();
            project.DeactivatedAt.Should().BeNull();
            project.UpdatedAt.Should().BeOnOrAfter(beforeUpdate);
        }

        [Fact]
        public void AddMember_ShouldAddMember_WithoutTouchingUpdatedAt()
        {
            var project = CreateValidProject();
            var beforeUpdate = project.UpdatedAt;
            var newMemberId = "NewMember";

            project.AddMember(newMemberId);

            project.Members.Should().Contain(m => m.UserId == newMemberId);
            project.UpdatedAt.Should().Be(beforeUpdate);
        }

        [Fact]
        public void AddMember_ShouldThrow_WhenMemberExistAndActive()
        {
            var project = CreateValidProject();
            var newMemberId = "NewMember";

            project.AddMember(newMemberId);

            var act = () => project.AddMember(newMemberId);

            act.Should()
                .Throw<InvalidOperationException>()
                .WithMessage("*active member*");
        }

        [Fact]
        public void AddMember_ShouldThrow_WhenMemberExistsButIsInactive()
        {
            var project = CreateValidProject();
            var newMemberId = "NewMember";

            project.AddMember(newMemberId);
            var latestUpdate = project.UpdatedAt;

            var member = project.Members.First(m => m.UserId == newMemberId);

            member.Should().NotBeNull();

            member.Leave();
            var act = () => project.AddMember(newMemberId);

            act.Should()
                .Throw<InvalidOperationException>()
                .WithMessage("*Use RejoinMember*");

            member.IsActive.Should().BeFalse();
            project.UpdatedAt.Should().Be(latestUpdate);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void AddMember_ShouldThrow_WhenUserIdIsNullOrEmpty(string? userId)
        {
            var project = CreateValidProject();

            var act = () => project.AddMember(userId!);
            
            act.Should()
                .Throw<ArgumentException>()
                .WithMessage("*required*");
        }

        [Fact]
        public void ChangeMemberRole_ShouldChangeMemberRole_AndTouchUpdatedAt()
        {
            var project = CreateValidProject();
            var newMemberId = "NewMember";

            project.AddMember(newMemberId);
            var latestUpdate = project.UpdatedAt;

            project.ChangeMemberRole(newMemberId, ProjectRoles.Member);

            var member = project.Members.First(m => m.UserId == newMemberId);

            member.Should().NotBeNull();
            member.ProjectRole.Should().Be(ProjectRoles.Member);
            project.UpdatedAt.Should().BeOnOrAfter(latestUpdate);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void ChangeMemberRole_ShouldThrow_WhenRoleIsNullOrEmpty(string? role)
        {
            var project = CreateValidProject();

            var act = () => project.ChangeMemberRole(_ownerId, role!);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage("*required*");
        }

        [Fact]
        public void ChangeMemberRole_ShouldThrow_WhenMemberDoesNotExist()
        {
            var project = CreateValidProject();

            var act = () => project.ChangeMemberRole("AnotherUser", ProjectRoles.Member);

            act.Should()
                .Throw<InvalidOperationException>()
                .WithMessage("*not found*");
        }

        [Fact]
        public void ChangeMemberRole_ShouldThrow_WhenMemberIsOwner()
        {
            var project = CreateValidProject();

            var act = () => project.ChangeMemberRole(_ownerId, ProjectRoles.Member);

            act.Should()
                .Throw<InvalidOperationException>()
                .WithMessage("*Cannot change role*");
        }

        [Theory]
        [InlineData(ProjectRoles.Owner)]
        [InlineData(" owner ")]
        public void ChangeMemberRole_ShouldThrow_WhenAssigningOwnerRole(string role)
        {
            var project = CreateValidProject();
            var newOwnerId = "NewOwner";
            project.AddMember(newOwnerId);

            var act = () => project.ChangeMemberRole(newOwnerId, role);

            act.Should()
                .Throw<InvalidOperationException>()
                .WithMessage("*TransferOwnership*");
        }

        [Fact]
        public void TransferOwnership_ShouldPromoteNewOwner_AndDemotePreviousOwner()
        {
            var project = CreateValidProject();
            var newOwnerId = "NewOwner";

            project.AddMember(newOwnerId);

            project.TransferOwnership(newOwnerId);

            var previousOwner = project.Members.First(m => m.UserId == _ownerId);
            var newOwner = project.Members.First(m => m.UserId == newOwnerId);

            project.OwnerUserId.Should().Be(newOwnerId);
            newOwner.ProjectRole.Should().Be(ProjectRoles.Owner);
            newOwner.IsActive.Should().BeTrue();
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            previousOwner.IsActive.Should().BeTrue();
            previousOwner.LeftAt.Should().BeNull();
            project.Members.Count(m => m.ProjectRole == ProjectRoles.Owner).Should().Be(1);
        }

        [Fact]
        public void TransferOwnership_ShouldDeactivatePreviousOwnerMembership_WhenRequested()
        {
            var project = CreateValidProject();
            var newOwnerId = "NewOwner";

            project.AddMember(newOwnerId);

            project.TransferOwnership(newOwnerId, deactivateDemotedOwners: true);

            var previousOwner = project.Members.First(m => m.UserId == _ownerId);

            project.OwnerUserId.Should().Be(newOwnerId);
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            previousOwner.IsActive.Should().BeFalse();
            previousOwner.LeftAt.Should().NotBeNull();
            project.Members.Count(m => m.ProjectRole == ProjectRoles.Owner).Should().Be(1);
        }

        [Fact]
        public void TransferOwnership_ShouldWorkAfterDeactivateAndReactivate()
        {
            var project = CreateValidProject();
            var newOwnerId = "NewOwner";

            project.AddMember(newOwnerId);
            project.Deactivate();
            project.Activate();
            project.RejoinMember(newOwnerId);

            project.TransferOwnership(newOwnerId);

            var previousOwner = project.Members.First(m => m.UserId == _ownerId);
            var newOwner = project.Members.First(m => m.UserId == newOwnerId);

            project.OwnerUserId.Should().Be(newOwnerId);
            previousOwner.IsActive.Should().BeTrue();
            previousOwner.LeftAt.Should().BeNull();
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            newOwner.IsActive.Should().BeTrue();
            newOwner.ProjectRole.Should().Be(ProjectRoles.Owner);
        }

        [Fact]
        public void TransferOwnership_ShouldThrow_WhenCurrentOwnerMembershipIsInactive()
        {
            var project = CreateValidProject();
            var newOwnerId = "NewOwner";

            project.AddMember(newOwnerId);
            project.Members.Single(m => m.UserId == _ownerId).Leave();

            var act = () => project.TransferOwnership(newOwnerId);

            act.Should()
                .Throw<InvalidOperationException>()
                .WithMessage("Cannot transfer ownership from an inactive owner.");
        }

        [Fact]
        public void TransferOwnership_ShouldThrow_WhenTargetMemberIsInactive()
        {
            var project = CreateValidProject();
            var newOwnerId = "NewOwner";

            project.AddMember(newOwnerId);
            project.Members.Single(m => m.UserId == newOwnerId).Leave();

            var act = () => project.TransferOwnership(newOwnerId);

            act.Should()
                .Throw<InvalidOperationException>()
                .WithMessage("Cannot transfer ownership to an inactive member.");
        }

        [Fact]
        public void TransferOwnership_ShouldDeactivatePreviousOwner_WhenProjectIsInactive()
        {
            var project = CreateValidProject();
            var newOwnerId = "NewOwner";

            project.AddMember(newOwnerId);
            project.Deactivate();

            project.TransferOwnership(newOwnerId);

            var previousOwner = project.Members.First(m => m.UserId == _ownerId);
            var newOwner = project.Members.First(m => m.UserId == newOwnerId);

            project.IsActive.Should().BeFalse();
            project.OwnerUserId.Should().Be(newOwnerId);
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            previousOwner.IsActive.Should().BeFalse();
            previousOwner.LeftAt.Should().NotBeNull();
            newOwner.ProjectRole.Should().Be(ProjectRoles.Owner);
            newOwner.IsActive.Should().BeTrue();
            newOwner.LeftAt.Should().BeNull();

            project.TransferOwnership(_ownerId);

            project.OwnerUserId.Should().Be(_ownerId);
            project.Members.First(m => m.UserId == _ownerId).ProjectRole.Should().Be(ProjectRoles.Owner);
            project.Members.First(m => m.UserId == _ownerId).IsActive.Should().BeTrue();
            project.Members.First(m => m.UserId == _ownerId).LeftAt.Should().BeNull();
        }

        [Fact]
        public void TransferOwnershipAsAdmin_ShouldTransfer_WhenCurrentOwnerMembershipIsInactive()
        {
            var project = CreateValidProject();
            var newOwnerId = "NewOwner";

            project.AddMember(newOwnerId);
            project.Members.Single(m => m.UserId == _ownerId).Leave();

            project.TransferOwnershipAsAdmin(newOwnerId);

            var previousOwner = project.Members.First(m => m.UserId == _ownerId);
            var newOwner = project.Members.First(m => m.UserId == newOwnerId);

            project.OwnerUserId.Should().Be(newOwnerId);
            previousOwner.IsActive.Should().BeFalse();
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            newOwner.ProjectRole.Should().Be(ProjectRoles.Owner);
        }

        [Fact]
        public void TransferOwnershipAsAdmin_ShouldReactivateTargetMember_WhenTargetMembershipIsInactive()
        {
            var project = CreateValidProject();
            var newOwnerId = "NewOwner";

            project.AddMember(newOwnerId);
            project.Members.Single(m => m.UserId == newOwnerId).Leave();

            project.TransferOwnershipAsAdmin(newOwnerId);

            var previousOwner = project.Members.First(m => m.UserId == _ownerId);
            var newOwner = project.Members.First(m => m.UserId == newOwnerId);

            project.OwnerUserId.Should().Be(newOwnerId);
            previousOwner.IsActive.Should().BeTrue();
            previousOwner.LeftAt.Should().BeNull();
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            newOwner.IsActive.Should().BeTrue();
            newOwner.LeftAt.Should().BeNull();
            newOwner.ProjectRole.Should().Be(ProjectRoles.Owner);
        }

        [Fact]
        public void TransferOwnershipAsAdmin_ShouldAddTargetMember_WhenTargetIsNotProjectMember()
        {
            var project = CreateValidProject();
            var newOwnerId = "NewOwner";

            project.TransferOwnershipAsAdmin(newOwnerId);

            var previousOwner = project.Members.First(m => m.UserId == _ownerId);
            var newOwner = project.Members.First(m => m.UserId == newOwnerId);

            project.OwnerUserId.Should().Be(newOwnerId);
            previousOwner.IsActive.Should().BeTrue();
            previousOwner.LeftAt.Should().BeNull();
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            newOwner.IsActive.Should().BeTrue();
            newOwner.LeftAt.Should().BeNull();
            newOwner.ProjectRole.Should().Be(ProjectRoles.Owner);
        }

        [Fact]
        public void TransferOwnershipAsAdmin_ShouldDeactivateDemotedOwner_WhenProjectIsInactive()
        {
            var project = CreateValidProject();
            var newOwnerId = "NewOwner";

            project.AddMember(newOwnerId);
            project.Deactivate();

            project.TransferOwnershipAsAdmin(newOwnerId);

            var previousOwner = project.Members.First(m => m.UserId == _ownerId);
            var newOwner = project.Members.First(m => m.UserId == newOwnerId);

            project.IsActive.Should().BeFalse();
            project.OwnerUserId.Should().Be(newOwnerId);
            previousOwner.IsActive.Should().BeFalse();
            previousOwner.LeftAt.Should().NotBeNull();
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            newOwner.IsActive.Should().BeTrue();
            newOwner.LeftAt.Should().BeNull();
            newOwner.ProjectRole.Should().Be(ProjectRoles.Owner);
        }

        [Fact]
        public void TransferOwnershipAsAdmin_ShouldDeactivateDemotedOwner_WhenRequested()
        {
            var project = CreateValidProject();
            var newOwnerId = "NewOwner";

            project.AddMember(newOwnerId);

            project.TransferOwnershipAsAdmin(newOwnerId, deactivateDemotedOwners: true);

            var previousOwner = project.Members.First(m => m.UserId == _ownerId);
            var newOwner = project.Members.First(m => m.UserId == newOwnerId);

            project.OwnerUserId.Should().Be(newOwnerId);
            previousOwner.IsActive.Should().BeFalse();
            previousOwner.LeftAt.Should().NotBeNull();
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            newOwner.IsActive.Should().BeTrue();
            newOwner.LeftAt.Should().BeNull();
            newOwner.ProjectRole.Should().Be(ProjectRoles.Owner);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TransferOwnership_ShouldDemoteAllOtherOwners_AndPreserveUnrelatedMembers(bool asAdmin)
        {
            var project = CreateValidProject();
            const string newOwnerId = "NewOwner";
            const string additionalOwnerId = "AdditionalOwner";
            const string unrelatedMemberId = "UnrelatedMember";
            project.AddMember(newOwnerId);
            project.AddMember(additionalOwnerId);
            project.AddMember(unrelatedMemberId);

            var additionalOwner = project.Members.Single(m => m.UserId == additionalOwnerId);
            additionalOwner.ChangeRole("oWnEr");
            var unrelatedMember = project.Members.Single(m => m.UserId == unrelatedMemberId);
            var unrelatedJoinedAt = unrelatedMember.JoinedAt;

            if (asAdmin)
            {
                project.TransferOwnershipAsAdmin(newOwnerId);
            }
            else
            {
                project.TransferOwnership(newOwnerId);
            }

            project.OwnerUserId.Should().Be(newOwnerId);
            project.Members.Should().ContainSingle(m => m.ProjectRole == ProjectRoles.Owner)
                .Which.UserId.Should().Be(newOwnerId);
            project.Members.Single(m => m.UserId == _ownerId).ProjectRole.Should().Be(ProjectRoles.Member);
            additionalOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            project.Members.Should().OnlyContain(m => m.IsActive && m.LeftAt == null);
            unrelatedMember.ProjectRole.Should().Be(ProjectRoles.Member);
            unrelatedMember.JoinedAt.Should().Be(unrelatedJoinedAt);
        }

        [Fact]
        public void TransferOwnership_ShouldPreserveState_WhenAnotherOwnerMembershipIsInactive()
        {
            var project = CreateValidProject();
            const string newOwnerId = "NewOwner";
            const string additionalOwnerId = "AdditionalOwner";
            project.AddMember(newOwnerId);
            project.AddMember(additionalOwnerId);

            var additionalOwner = project.Members.Single(m => m.UserId == additionalOwnerId);
            additionalOwner.ChangeRole(ProjectRoles.Owner);
            additionalOwner.Leave();
            var leftAt = additionalOwner.LeftAt;
            var updatedAt = project.UpdatedAt;

            var act = () => project.TransferOwnership(newOwnerId);

            act.Should().Throw<InvalidOperationException>()
                .WithMessage("Cannot transfer ownership while an inactive member has the owner role.");
            project.OwnerUserId.Should().Be(_ownerId);
            project.UpdatedAt.Should().Be(updatedAt);
            project.Members.Should().HaveCount(3);
            project.Members.Single(m => m.UserId == _ownerId).ProjectRole.Should().Be(ProjectRoles.Owner);
            project.Members.Single(m => m.UserId == newOwnerId).ProjectRole.Should().Be(ProjectRoles.Member);
            additionalOwner.ProjectRole.Should().Be(ProjectRoles.Owner);
            additionalOwner.IsActive.Should().BeFalse();
            additionalOwner.LeftAt.Should().Be(leftAt);
        }

        [Fact]
        public void RemoveMember_ShouldRemoveMember_WithoutTouchingUpdatedAt()
        {
            var project = CreateValidProject();
            var newMemberId = "NewMember";

            project.AddMember(newMemberId);
            var latestUpdate = project.UpdatedAt;

            project.RemoveMember(newMemberId);
            var member = project.Members.First(m => m.UserId == newMemberId);

            member.IsActive.Should().BeFalse();
            project.UpdatedAt.Should().Be(latestUpdate);
        }

        [Fact]
        public void RemoveMember_ShouldBeIdempotent_WhenMemberAlreadyInactive()
        {
            var project = CreateValidProject();
            const string memberId = "NewMember";

            project.AddMember(memberId);
            project.RemoveMember(memberId);

            var member = project.Members.First(m => m.UserId == memberId);
            var leftAt = member.LeftAt;

            project.RemoveMember(memberId);

            member.IsActive.Should().BeFalse();
            member.LeftAt.Should().Be(leftAt);
        }

        [Fact]
        public void RemoveMember_ShouldThrow_WhenMemberDoesNotExist()
        {
            var project = CreateValidProject();

            var act = () => project.RemoveMember("AnotherUser");

            act.Should()
                .Throw<InvalidOperationException>()
                .WithMessage("*not a member*");
        }

        [Fact]
        public void RemoveMember_ShouldThrow_WhenMemberIsOwner()
        {
            var project = CreateValidProject();

            var act = () => project.RemoveMember(_ownerId);

            act.Should()
                .Throw<InvalidOperationException>()
                .WithMessage("*Cannot remove*");
        }

        [Fact]
        public void RejoinMember_ShouldReactivateInactiveMember()
        {
            var project = CreateValidProject();
            const string memberId = "NewMember";

            project.AddMember(memberId);
            project.RemoveMember(memberId);

            project.RejoinMember(memberId);

            var member = project.Members.First(m => m.UserId == memberId);
            member.IsActive.Should().BeTrue();
            member.LeftAt.Should().BeNull();
        }

        [Fact]
        public void RejoinMember_ShouldThrow_WhenMemberDoesNotExist()
        {
            var project = CreateValidProject();

            var act = () => project.RejoinMember("AnotherUser");

            act.Should()
                .Throw<InvalidOperationException>()
                .WithMessage("*not a member*");
        }

        [Fact]
        public void RejoinMember_ShouldThrow_WhenMemberAlreadyActive()
        {
            var project = CreateValidProject();
            const string memberId = "NewMember";
            project.AddMember(memberId);

            var act = () => project.RejoinMember(memberId);

            act.Should()
                .Throw<InvalidOperationException>()
                .WithMessage("*already an active member*");
        }

        [Fact]
        public void RejoinMember_ShouldThrow_WhenMemberIsOwner()
        {
            var project = CreateValidProject();

            var act = () => project.RejoinMember(_ownerId);

            act.Should()
                .Throw<InvalidOperationException>()
                .WithMessage("*Owner cannot be rejoined*");
        }

        private static Project CreateValidProject(
            string name = "Test Project",
            string description = "Test Description",
            string ownerUserId = "User-123",
            DateTime? startDate = null,
            DateTime? endDate = null)
        {
            return new Project(name, description, ownerUserId, startDate, endDate);
        }
    }
}
